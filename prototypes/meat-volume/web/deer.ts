// The deer: its outlines, its coat and every part of it that is drawn and not cut.
// C# asks here for the outlines (to fill the grid that a knife can cut), for the
// pigment of the hide and for plain faces to touch. What is seen is built by
// DeerView on the thread that draws. Lengths are metres of the deer as it was
// drawn: it hangs by the hocks, y up, x towards the belly, z to its near side.
// Made after photographs of sika deer.
type Vec = [number, number, number];
type Surface = (u: number, v: number) => Vec;
type Knot = [x: number, y: number, z: number, deep: number, wide: number];
type Lot = { v: number[]; i: number[]; c: number[] };
enum DeerPart { Body, Tail, Loop, LoopFar, TailCoat, TailCoatFar, Head, Horn, Eye, HornFar, EyeFar, Ear, EarFar, Leg }

const TAU = 2 * Math.PI, single = Math.fround;
const clamp01 = (t: number) => t < 0 ? 0 : t > 1 ? 1 : t;
const ease = (t: number) => { t = clamp01(t); return t * t * (3 - 2 * t); };
const lerp = (a: number, b: number, t: number) => a + (b - a) * t;
const add = (a: Vec, b: Vec): Vec => [a[0] + b[0], a[1] + b[1], a[2] + b[2]];
const sub = (a: Vec, b: Vec): Vec => [a[0] - b[0], a[1] - b[1], a[2] - b[2]];
const times = (a: Vec, t: number): Vec => [a[0] * t, a[1] * t, a[2] * t];
const dot = (a: Vec, b: Vec) => a[0] * b[0] + a[1] * b[1] + a[2] * b[2];
const cross = (a: Vec, b: Vec): Vec => [a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0]];
const unit = (a: Vec): Vec => times(a, 1 / Math.sqrt(dot(a, a)));
const blend = (a: Vec, b: Vec, t: number): Vec => [lerp(a[0], b[0], t), lerp(a[1], b[1], t), lerp(a[2], b[2], t)];
const mix = (a: Vec, b: Vec, t: number) => blend(a, b, clamp01(t));
const half = (a: Vec, b: Vec): Vec => times(add(a, b), .5);
/** Roughness as the camp material reads it from the first texture coordinate. */
const gloss = (rough: number) => 18 + .5 * Math.min(.94, Math.max(.13, rough));

/** Smooth noise, 0 to 1. The same numbers as MeatJuice.Patch. */
function spot(x: number, y: number, z: number) {
  x = single(x + 50); y = single(y + 50); z = single(z + 50);
  const i = x | 0, j = y | 0, k = z | 0;
  let a = x - i, b = y - j, c = z - k;
  a *= a * (3 - 2 * a); b *= b * (3 - 2 * b); c *= c * (3 - 2 * c);
  const at = (i: number, j: number, k: number) => {
    let h = Math.imul(i, 374761393) + Math.imul(j, 668265263) + Math.imul(k, 1274126177) | 0;
    h = Math.imul(h ^ h >>> 13, 1274126177);
    return ((h ^ h >>> 16) & 0xffff) / 65535;
  };
  const row = (j: number, k: number) => lerp(at(i, j, k), at(i + 1, j, k), a);
  const sheet = (k: number) => lerp(row(j, k), row(j + 1, k), b);
  return lerp(sheet(k), sheet(k + 1), c);
}
const grain = (p: Vec, per: number) => spot(p[0] * per, p[1] * per, p[2] * per);

/** Knuth's subtractive generator: one seed always grows the same coat. */
class SeededRandom {
  private readonly s = new Int32Array(56);
  private a = 0;
  private b = 21;
  constructor(seed: number) {
    const most = 0x7fffffff, s = this.s;
    let last = 161803398 - Math.abs(seed), next = 1;
    s[55] = last;
    for (let i = 1, at = 0; i < 55; i++) {
      at = (at + 21) % 55;
      s[at] = next;
      next = last - next;
      if (next < 0) next += most;
      last = s[at];
    }
    for (let round = 1; round < 5; round++) for (let i = 1; i < 56; i++) {
      s[i] -= s[1 + (i + 30) % 55];
      if (s[i] < 0) s[i] += most;
    }
  }
  /** A whole number below 2^31. */
  whole() {
    if (++this.a >= 56) this.a = 1;
    if (++this.b >= 56) this.b = 1;
    let n = this.s[this.a] - this.s[this.b];
    if (n === 0x7fffffff) n--;
    if (n < 0) n += 0x7fffffff;
    return this.s[this.a] = n;
  }
  next(): number {
    const value = single(this.whole() / 0x7fffffff);
    return value < 1 ? value : this.next();
  }
}

/** Oval cross sections along a limb, joined by a smooth curve. */
function loft(...k: Knot[]): Surface {
  return (u, v) => {
    let t = clamp01(v) * (k.length - 1);
    const i = Math.min(k.length - 2, Math.trunc(t));
    t -= i;
    const f = k[Math.max(0, i - 1)], g = k[i], h = k[i + 1], j = k[Math.min(k.length - 1, i + 2)];
    const at = (n: number) => g[n] + .5 * t * (h[n] - f[n] + t * (2 * f[n] - 5 * g[n] + 4 * h[n] - j[n] + t * (3 * (g[n] - h[n]) + j[n] - f[n])));
    return [at(0) + Math.cos(u * TAU) * at(3), at(1), at(2) + Math.sin(u * TAU) * at(4)];
  };
}

const deerSize = .84;
/** Where the grid of the meat lies in the deer, scaled: its middle up the back and towards the belly, and its ends. */
const meatHigh = .826, meatAcross = .019, meatFront = -.772, meatTail = .275;
const elbowDrawn = .548, elbowEnd = .500, hindTop = (meatHigh + meatTail - .007) / deerSize;

const trunkShape = loft(
  [-.035, 1.292, 0, .002, .002], [-.030, 1.254, 0, .064, .066], [-.016, 1.160, 0, .098, .089], [-.012, 1.055, 0, .097, .077],
  [-.005, .960, 0, .101, .071], [-.002, .925, 0, .104, .073], [.001, .890, 0, .108, .076], [.004, .855, 0, .113, .080],
  [.008, .820, 0, .119, .084], [.013, .785, 0, .125, .088], [.018, .750, 0, .131, .091], [.022, .715, 0, .135, .093],
  [.024, .680, 0, .136, .093], [.023, .645, 0, .133, .090], [.021, .610, 0, .127, .084], [.014, .545, 0, .108, .072],
  [.000, .465, 0, .083, .059], [-.016, .375, 0, .062, .049], [-.026, .285, 0, .046, .040]);
const skullShape = loft(
  [-.026, .330, 0, .040, .034], [-.029, .285, 0, .0475, .0405], [-.032, .245, 0, .056, .047], [-.033, .208, 0, .055, .050],
  [-.028, .172, 0, .048, .042], [-.023, .135, 0, .038, .030], [-.021, .095, 0, .030, .0235], [-.021, .060, 0, .0275, .0225],
  [-.022, .036, 0, .023, .0195], [-.023, .024, 0, .013, .012], [-.023, .021, 0, .001, .001]);
const hindShape = (side: number) => loft(
  [.020, 1.004, side * .039, .023, .014], [.019, 1.071, side * .052, .067, .037], [.009, 1.163, side * .068, .082, .046],
  [.003, 1.246, side * .087, .069, .035], [.009, 1.301, side * .099, .046, .025], [-.012, 1.361, side * .109, .028, .018],
  [-.028, 1.408, side * .114, .020, .014], [-.022, 1.454, side * .118, .014, .011], [-.006, 1.523, side * .122, .012, .010],
  [.014, 1.614, side * .124, .011, .009], [.024, 1.662, side * .125, .014, .012], [.034, 1.694, side * .125, .011, .010]);
// The shoulder starts inside the chest. The elbow turns forwards below it.
const frontShape = (side: number) => loft(
  [.010, .733, side * .046, .018, .009], [.014, .712, side * .056, .040, .017], [.035, .662, side * .067, .064, .027],
  [.063, .586, side * .073, .058, .029], [.079, .517, side * .073, .040, .023], [.081, .462, side * .070, .027, .018],
  [.099, .412, side * .064, .018, .015], [.123, .328, side * .060, .014, .012], [.133, .285, side * .059, .016, .013],
  [.141, .205, side * .057, .010, .009], [.145, .139, side * .056, .013, .011], [.148, .104, side * .056, .011, .009]);
const tailShape = loft(
  [-.069, 1.252, 0, .010, .015], [-.091, 1.237, 0, .016, .024], [-.107, 1.210, 0, .015, .023],
  [-.118, 1.183, 0, .010, .015], [-.120, 1.163, 0, .001, .002]);

const middleOf = (at: Surface, v: number) => half(at(0, v), at(.5, v));
/** The row of a surface at a height. */
function down(of: Surface, high: number) {
  const falls = of(.25, 1)[1] < of(.25, 0)[1];
  let lo = 0, hi = 1;
  for (let n = 0; n < 24; n++) { const v = (lo + hi) / 2; if (of(.25, v)[1] > high === falls) lo = v; else hi = v; }
  return lo;
}
/** Only the shank is drawn: the thigh is meat, and the surface closes inside it. */
function hindDrawn(side: number): Surface {
  const hind = hindShape(side), up = middleOf(hind, 1)[1] > middleOf(hind, 0)[1];
  let lo = 0, hi = 1;
  for (let n = 0; n < 24; n++) { const v = (lo + hi) / 2; if (middleOf(hind, v)[1] > hindTop - .012 === up) hi = v; else lo = v; }
  const end = middleOf(hind, lo);
  return (u, v) => {
    const p = hind(u, v);
    if (p[1] >= hindTop) return p;
    const t = (hindTop - p[1]) / .012;
    return t >= 1 ? end : blend(p, blend(middleOf(hind, v), end, t), ease(t));
  };
}
/** The foreleg from the elbow on. */
function frontDrawn(side: number): Surface {
  const front = frontShape(side);
  let lo = 0, hi = 1;
  for (let n = 0; n < 24; n++) { const v = (lo + hi) / 2; if (middleOf(front, v)[1] > elbowDrawn) lo = v; else hi = v; }
  return (u, v) => { const at = lo + (1 - lo) * v; return blend(middleOf(front, at), front(u, at), .04 + .96 * ease(v / .035)); };
}

/** What C# needs to fill the grid: outlines every 5 mm from the muzzle to the hocks, bones and places of the head, in metres of the meat. */
class DeerOutline {
  static readonly from = -.80;
  static readonly rows = 221;
  readonly trunk = new Float64Array(DeerOutline.rows * 3);
  readonly thigh = new Float64Array(DeerOutline.rows * 4);
  readonly shoulder = new Float64Array(DeerOutline.rows * 4);
  /** Each bone: both ends, and its radius at either end. */
  readonly legBones = this.bones([[-.012, 1.105, .040], [-.010, 1.110, .058], .0120, .0135], [[-.010, 1.110, .058], [.020, 1.262, .086], .0095, .0100],
    [[.020, 1.262, .086], [.022, 1.282, .094], .0150, .0140], [[.020, 1.285, .095], [-.014, 1.400, .112], .0100, .0080]);
  readonly shoulderBones = this.bones([[.026, .655, .058], [.060, .592, .070], .0070, .0110], [[.060, .592, .070], [.080, .505, .073], .0100, .0085]);
  /** Antlers, ears and eyes, the near one first. */
  readonly anchors = new Float64Array(([[-.066, .238, .022], [-.068, .284, .030], [-.046, .196, .047]] as Vec[])
    .flatMap(([x, y, z]) => [z, -z].flatMap(side => DeerOutline.rest([x, y, side]))));

  constructor() {
    const oval = (of: Surface, many: number, end = 1) => Array.from({ length: many + 1 }, (_, n) => {
      const v = n / many * end, a = of(0, v), b = of(.5, v), c = of(.25, v), d = of(.75, v);
      return [a[1], c[2], d[2], (a[0] - b[0]) / 2, (a[0] + b[0]) / 2].map(t => t * deerSize);
    });
    const near = (rows: number[][], high: number) => rows.reduce((best, r) => Math.abs(r[0] - high) < Math.abs(best[0] - high) ? r : best);
    const trunk = oval(trunkShape, 1200), skull = oval(skullShape, 800);
    const hind = oval(hindShape(1), 1600, .82), front = oval(frontShape(1), 1600);
    const low = Math.min(...hind.map(r => r[0])), top = Math.max(...front.map(r => r[0]));
    for (let n = 0; n < DeerOutline.rows; n++) {
      const high = meatHigh + DeerOutline.from + n * .005, over = ease((.345 * deerSize - high) / (.050 * deerSize));
      const r = near(trunk, high), h = near(skull, high);
      // Below the throat the skull takes over from the neck.
      this.trunk.set([lerp(r[1], h[1], over), lerp(r[3], h[3], over), lerp(r[4], h[4], over) - meatAcross], n * 3);
      if (high >= low) this.limb(this.thigh, n, near(hind, high), 1);
      const end = ease((high / deerSize - elbowEnd) / .040); // the real foreleg ends at the elbow
      if (high <= top && end > .02) this.limb(this.shoulder, n, near(front, high), end);
    }
  }
  private limb(into: Float64Array, n: number, r: number[], end: number) {
    into.set([(r[1] - r[2]) / 2 * end, r[3] * end, (r[1] + r[2]) / 2, r[4] - meatAcross], n * 4);
  }
  private bones(...all: [Vec, Vec, number, number][]) {
    return new Float64Array(all.flatMap(([a, b, ra, rb]) => [...DeerOutline.rest(a), ...DeerOutline.rest(b), ra, rb]));
  }
  /** A place of the drawing in the uncut meat: along the back, out of the side, towards the belly. */
  static rest([x, y, z]: Vec): Vec { return [y * deerSize - meatHigh, z * deerSize, x * deerSize - meatAcross]; }
  /** How far the middle of the trunk lies towards the belly. */
  centre(x: number) {
    const t = Math.min(DeerOutline.rows - 1, Math.max(0, (x - DeerOutline.from) / .005)), n = Math.min(DeerOutline.rows - 2, Math.trunc(t));
    return lerp(this.trunk[n * 3 + 2], this.trunk[n * 3 + 5], t - n);
  }
}

/** The pigment of the uncut hide, so that every marking stays with its piece. Places are those of the meat. */
class DeerHide {
  constructor(private readonly outline: DeerOutline) {}

  /** Tone in the upper and white in the lower 16 bits. */
  pigment(x: number, y: number, z: number) {
    const [tone, pale] = this.summer(x, y, z);
    return Math.trunc(clamp01(tone) * 65535) << 16 | Math.trunc(clamp01(pale) * 65535);
  }

  summer(x: number, y: number, z: number): [tone: number, pale: number] {
    const along = (x + meatHigh) / deerSize, side = Math.abs(y) / deerSize, chest = (z + meatAcross) / deerSize;
    const p: Vec = [chest, along, side], variation = grain(p, 33) - .5;
    // Follow the changing centre of the thorax rather than projecting a grid onto the side.
    const turn = Math.atan2(z - this.outline.centre(x), Math.max(.001, side * deerSize));
    const arc = (turn + Math.PI / 2) * .095, skin = arc + .007 * variation;
    // The brown mantle reaches farther down the nape than the throat.
    const mantle = along - .43 * chest + .029 * variation;
    const trunk = ease((mantle - .30) / .39) * ease((1.320 - along) / .120);
    const spine = 1 - ease((skin - .018) / .038);
    let tone = lerp(.43, .49 + .35 * ease((skin - .030) / .122), trunk) - (.085 + .305 * trunk) * spine;
    let pale = ease((skin - .201) / .084) * trunk;
    if (along < .56) {
      const cheek = ease((.355 - along) / .09), brow = ease((-.048 - chest) / .026) * cheek;
      const jaw = ease((chest + .018) / .025) * ease((.280 - along) / .12);
      const mouth = ease((.112 - along) / .054) * ease((chest + .050) / .022);
      const throat = ease((skin - .170) / .085) * ease((.56 - along) / .13);
      const eye = this.oval((chest + .046) / .042, (along - .196) / .031) * ease((side - .018) / .017);
      tone += .053 * cheek - .21 * brow;
      pale = Math.max(pale, .42 * throat, .70 * eye, jaw, mouth);
      const nose = ease((.074 - along) / .016);
      tone *= 1 - .93 * nose;
      pale *= 1 - nose;
    }
    if (along > .44) {
      // Long scapula, tucked flank, crest of the pelvis and the swell of the thigh.
      // Tone also supplies the shallow change in normal under the guard hairs.
      const blade = along - .623 + .54 * chest;
      const shoulder = this.oval(blade / .102, (chest + .002) / .136), hollow = this.oval((blade - .098) / .062, (chest - .006) / .106);
      const waist = this.oval((along - .971 - .36 * chest) / .112, (chest - .032) / .118);
      const thigh = this.oval((along - 1.146 + .40 * chest) / .152, (chest - .018) / .102);
      const hip = this.oval((along - 1.071) / .075, (chest + .071) / .043);
      const ribs = ease((along - .68) / .085) * ease((.977 - along) / .098) * ease((1 - Math.abs(turn)) / .54);
      const rib = Math.cos((x + .012 * turn) * (TAU / .024));
      tone += ease(side / .053) * (.142 * shoulder - .168 * hollow - .226 * waist + .144 * thigh + .187 * hip + .037 * ribs * rib);
      const foreleg = ease((chest - .074) / .066) * ease((.66 - along) / .11);
      tone = lerp(tone, .423, foreleg);
      pale *= 1 - foreleg;
      if (along > .53 && along < 1.21)
        pale = Math.max(pale, this.flecks(along, skin, y < 0) * ease((along - .53) / .078) * ease((1.21 - along) / .088));
      if (along > 1.045) {
        const d = (along - 1.238) / .126;
        // Round the ends of the rump patch and break its dark rim into tufts.
        const end = Math.abs(d) - 1, flank = (chest + .029 + .048 * d * d) / .080;
        const corner = Math.max(0, .38 - Math.abs(end - flank)), tips = grain(p, 91) - .5;
        const margin = Math.max(end, flank) + .66 * corner * corner + .21 * variation + .14 * tips;
        const white = 1 - ease((margin + .15) / .30);
        const border = ease((margin + .085) / .12) * (1 - ease((margin - .062) / .12)) * ease((variation + .55 * tips + .12) / .23);
        tone = lerp(tone, .115, border);
        pale = lerp(pale, .94 * white, Math.max(white, border));
        pale = Math.max(pale, .52 * ease((.082 - side) / .050) * ease((along - 1.12) / .1) * ease((chest + .028) / .05));
      }
    }
    return [clamp01(tone + .078 * variation), pale];
  }
  private oval(x: number, y: number) { const f = Math.max(0, 1 - x * x - y * y); return f * f; }

  // Narrow paired dorsal rows open out over the ribs. Each has its own pitch,
  // drift and gaps. The closer spots just above the belly touch in places.
  private static readonly rows = [[.026, .035], [.054, .046], [.087, .039], [.119, .051], [.158, .043], [.192, .023]];
  private flecks(along: number, arc: number, far: boolean) {
    let best = 0;
    for (let row = 0; row < 6; row++) {
      const low = row === 5, [centre, pitch] = DeerHide.rows[row];
      let across = arc - centre;
      if (Math.abs(across) > .034) continue;
      const wave = Math.sin(15 * along + row * 2.31);
      across += (low ? .006 : .009) * wave;
      const position = along / pitch + row * .37 + .31 * wave, cell = Math.floor(position);
      for (let j = cell - 1; j <= cell + 1; j++) {
        let h = Math.imul(j * 173 + row * 3517 + (far ? 9283 : 37), 2654435761 | 0);
        h = Math.imul(h ^ h >>> 16, 2246822519 | 0);
        if ((h & 255) < (row === 0 ? 18 : low ? 43 : 51)) continue;
        const a = (h >>> 8 & 255) / 255, b = (h >>> 16 & 255) / 255, c = (h >>> 24) / 255;
        const width = low ? .0036 + .0044 * b : .0057 + .0035 * c, length = low ? .007 + .006 * c : width * (.95 + .46 * b);
        const u = (position - j - .5 - .54 * (a - .5)) * pitch / length;
        const v = (across + (low ? .007 : .014) * (b - .5)) / width + .19 * (a - .5) * u;
        // Leave a soft distance ramp across neighbouring samples. The fragment
        // shader brings the edge back between vertices, broken up by the nap.
        best = Math.max(best, clamp01(1.20 - .57 * Math.sqrt(u * u + v * v)) * (.78 + .22 * a));
      }
    }
    return best;
  }

  /** How long the hair is, 1 on the body: short on the face, none on the lids of the eyes. */
  nap(x: number, y: number, z: number) {
    if (x > -.45) return 1;
    const along = (x + meatHigh) / deerSize, ex = ((z + meatAcross) / deerSize + .046) / .030, ey = (along - .196) / .020;
    const eye = Math.abs(y) / deerSize > .018 ? ease((Math.sqrt(ex * ex + ey * ey) - .75) / .5) : 1;
    return lerp(1, .40, ease((.37 - along) / .11)) * (.05 + .95 * eye);
  }
}

/** Colours of what is drawn without a hide of its own. */
const coat = {
  shin: (p: Vec) => Math.max(ease((p[1] - 1.295) / .135), ease((.47 - p[1]) / .13) * ease((p[0] - .035) / .06)),
  /** Light spots in loose rows along the back and the flanks. */
  fleck([x, y, z]: Vec) {
    const room = ease((y - .50) / .07) * ease((1.19 - y) / .06) * ease((.062 - x) / .035);
    if (room <= 0) return 0;
    const round = Math.atan2(z, .02 - x) * .095 / .036, high = y / .046, i0 = Math.floor(round), j0 = Math.floor(high);
    let best = 9;
    for (let i = i0 - 1; i <= i0 + 1; i++) for (let j = j0 - 1; j <= j0 + 1; j++) {
      const noise = (s: number, t: number) => { const a = single(single(Math.sin(single(single(i * single(s)) + single(j * single(t))))) * single(43758.55)); return a - Math.floor(a); };
      const a = noise(127.1, 311.7), b = noise(269.5, 183.3);
      if (a + b < .42) continue;
      best = Math.min(best, Math.hypot((round - i - .5 - .42 * (a - .5)) * .036, (high - j - .5 - .5 * (b - .5)) * .046 * .8) / (.0062 + .0035 * a));
    }
    return room * ease((1.25 - best) / .5);
  },
  body(p: Vec): Vec {
    const [x, y, z] = p, noise = grain(p, 24), streak = spot(x * 176, y * 38, z * 176);
    const side = ease((x + .089 + .026 * (noise - .5)) / .089);
    const rump = ease((y - 1.105 + .027 * (noise - .5)) / .095) * ease((-.028 - x) / .054) * ease((1.355 - y) / .09);
    const chest = ease((x - .035) / .086) * ease((y - .48) / .12) * ease((1.17 - y) / .18);
    const inner = ease((.085 - Math.abs(z)) / .052) * ease((y - 1.10) / .09) * ease((x + .04) / .08);
    let c = mix([.034, .027, .022], [.098, .052, .027], side);
    c = mix(c, [.535, .442, .333], Math.max(.74 * rump, .26 * Math.max(chest, inner)));
    c = mix([c[0] * 1.40, c[1] * 1.14, c[2] * .92], [.50, .40, .29], .62 * this.fleck(p));
    c = mix(c, [.050, .035, .027], this.shin(p));
    // Soft occlusion where the legs meet the trunk and at the joints.
    const hollow = (cx: number, cy: number, w: number, h: number) => ease(1 - Math.hypot((x - cx) / w, (y - cy) / h));
    const shade = hollow(.010, .622, .056, .12) + hollow(-.025, 1.100, .052, .105) + hollow(-.023, 1.395, .064, .066) + hollow(.085, .453, .054, .056);
    return times(c, (.50 + .62 * streak + .38 * noise) * (1 - .32 * shade));
  },
  // Around each leg, follow the hair towards the hoof. The same angular coordinate
  // at successive cross sections keeps the streaks on the bent leg, without a seam.
  leg([, y, z]: Vec, u: number): Vec {
    const sn = Math.sin(u * TAU), cs = Math.cos(u * TAU), streak = spot(sn * 3.8, y * 16, cs * 3.8), fore = y < .60;
    const inner = ease(((z < 0 ? sn : -sn) - .18) / .76), joint = ease(1 - Math.abs(y - (fore ? .285 : 1.408)) / .052);
    const ankle = ease((fore ? .164 - y : y - 1.631) / .056);
    let c = mix([.265, .082, .032], [.12, .080, .055], .56 + .44 * ease((fore ? elbowDrawn - y : y - hindTop) / .105));
    c = mix(c, [.29, .219, .15], .38 * inner);
    return times(c, (.88 + .24 * streak) * (1 - .18 * joint - .28 * ankle - .14 * ease(cs)));
  },
  tail([, y]: Vec, u: number): Vec {
    const sn = Math.sin(u * TAU), cs = Math.cos(u * TAU);
    return times(mix([.56, .49, .38], [.070, .039, .023], .50 * ease((y - 1.228) / .024) + .32 * ease((cs - .54) / .44)),
      .89 + .22 * spot(sn * 3.8, y * 16, cs * 3.8));
  },
  head(p: Vec): Vec {
    const [x, y, z] = p, noise = grain(p, 40), streak = spot(x * 210, y * 60, z * 210);
    let c = mix([.105, .064, .037], [.160, .102, .060], noise);
    c = mix(c, times(this.body(p), 1.15), ease((y - .13) / .15)); // no border where the neck begins
    c = mix(c, [.052, .036, .026], .55 * ease((-.052 - x) / .022) * ease((y - .09) / .05)); // a darker brow
    c = mix(c, [.58, .50, .39], ease((x + .014) / .021) * ease((.215 - y) / .05)); // the throat and the chin
    c = mix(c, [.56, .49, .38], ease((.092 - y) / .023) * ease((y - .038) / .024));
    const pad = ease((.064 - y + .003 * (streak - .5)) / .014) * ease((.006 - x) / .013);
    const nostril = ease(1 - Math.hypot((x + .035) / .009, (y - .042 - .4 * (x + .035)) / .004));
    c = mix(c, times([.016, .012, .012], 1 - .76 * nostril), pad);
    // Shadow under the lash line, blending into the cheek.
    const ex = (x + .046) / .025, ey = (y - .196 - .0035 * ex * ex) / .019, side = ease((Math.abs(z) - .020) / .010), ring = 1 - Math.sqrt(ex * ex + ey * ey);
    c = mix(c, [.043, .023, .012], .83 * side * ease((ring + .24) / .5));
    c = mix(c, [.008, .006, .005], side * ease((ring - .38 - .38 * Math.abs(ey)) / .18));
    return times(c, .62 + .50 * streak + .25 * noise);
  },
};

/** One part of the deer while it is put together: eight numbers a point, as the materials read them. */
class DeerShape implements Lot {
  readonly v: number[] = [];
  readonly i: number[] = [];
  readonly c: number[] = [];
  private hung = false;
  get count() { return this.v.length / 8; }
  place(n: number): Vec { return [this.v[n * 8], this.v[n * 8 + 1], this.v[n * 8 + 2]]; }
  point(p: Vec, n: Vec, kind: number, colour: Vec) {
    this.v.push(p[0], p[1], p[2], n[0], n[1], n[2], kind, 0);
    this.c.push(colour[0], colour[1], colour[2], 1);
  }

  /** A sheet of points that share smooth normals. `way` tells which side is outside. */
  skin(across: number, rows: number, at: (a: number, b: number) => Vec, kind: number, colour: (a: number, b: number, p: Vec) => Vec, closed: boolean, way: (p: Vec) => Vec) {
    const wide = across + 1, mid = across >> 1, low = rows >> 1, a0 = at(mid, low);
    const turn = dot(cross(sub(at(mid + 1, low), a0), sub(at(mid + 1, low + 1), a0)), way(a0)) < 0;
    const own = (a: number) => { if (closed) a %= across; if (turn) a = across - a; return closed ? a % across : a; };
    const p: Vec[] = [], start = this.count;
    for (let b = 0; b <= rows; b++) for (let a = 0; a <= across; a++) p.push(at(own(a), b));
    const n: Vec[] = p.map(() => [0, 0, 0]);
    for (let b = 0; b < rows; b++) for (let a = 0; a < across; a++) {
      const i = b * wide + a, j = i + wide;
      for (const [x, y, z] of [[i, i + 1, j + 1], [i, j + 1, j]]) {
        const f = cross(sub(p[y], p[x]), sub(p[z], p[x]));
        for (const k of [x, y, z]) n[k] = add(n[k], f);
        this.i.push(start + x, start + y, start + z);
      }
    }
    if (closed) for (let b = 0; b <= rows; b++) { const i = b * wide, j = i + across; n[i] = n[j] = add(n[i], n[j]); }
    for (let k = 0; k < p.length; k++) {
      const a = turn ? across - k % wide : k % wide, c = colour(closed ? a % across : a, Math.trunc(k / wide), p[k]);
      this.point(p[k], dot(n[k], n[k]) > 1e-20 ? unit(n[k]) : [0, 1, 0], kind, c.map(t => Math.min(.94, Math.max(.004, t))) as Vec);
    }
  }

  hooves(ankle: Vec, direction: number) {
    for (const s of [-1, 1]) {
      const toe = loft([-.002, -.010, s * .004, .008, .005], [.001, .003, s * .005, .012, .007], [.006, .021, s * .007, .010, .006],
        [.011, .034, s * .008, .006, .004], [.013, .038, s * .009, .0005, .0005]);
      this.skin(12, 9, (a, b) => { const p = toe(a / 12, b / 9); return [ankle[0] + p[0], ankle[1] + p[1] * direction, ankle[2] + p[2]]; }, gloss(.43),
        (_, b) => mix([.040, .033, .026], [.017, .015, .014], b / 7), true, () => [-1, 0, 0]);
    }
  }

  /** Three tips share four roots. The angle and the light vary within the lock. */
  private tuft(next: () => number, p: Vec, up: Vec, way: Vec, length: number, shin: number, tone: Vec) {
    const side = unit(cross(up, way)), span = length * (.79 + .39 * next()) * lerp(1, .41, shin), root = add(p, times(up, .00019));
    const spread = times(add(side, times(up, .58 * (next() - .5))), .00052 * (.80 + .32 * next()));
    const shine = unit(add(sub(up, times(way, .13)), times(side, .20 * (next() - .5))));
    const c = times(tone, .86 + .27 * next()), kind = gloss(.61 - .06 * shin), k = this.count;
    for (let j = 0; j < 4; j++) this.point(add(root, times(spread, j - 1.5)), shine, kind, times(c, .68 + .18 * next()));
    for (let j = 0; j < 3; j++) {
      const lean = .11 * (next() - .5), rise = .14 * (.7 + .6 * next()), far = span * (.84 + .26 * next());
      const tip = add(add(root, times(spread, j - 1)), times(add(add(way, times(side, lean)), times(up, rise)), far));
      const light = j === 1 ? 1.04 : 1.08 + .23 * next();
      this.point(tip, shine, kind, times(c, light).map(t => Math.min(.94, t)) as Vec);
      this.i.push(k + j, k + j + 4, k + j + 1);
    }
  }
  /** One lot of short hair on a shank or the tail: on the side one sees first, or on the other one. */
  hair(many: number, at: Surface, seed: number, length: number, far = false) {
    const random = new SeededRandom(seed), next = () => random.next(), tail = at === tailShape, e = .004;
    const turn = at(.25, .51)[1] < at(.25, .50)[1] ? 1 : -1;
    for (let n = 0, tries = 0; n < many && tries < many * 8; tries++) {
      const u = next(), v = next(), facing = Math.sin(u * TAU - DeerView.turn);
      if (far ? facing >= -.10 : facing < -.20) continue;
      const p = at(u, v), du = sub(at(Math.min(1, u + e), v), at(Math.max(0, u - e), v)), dv = sub(at(u, Math.min(1, v + e)), at(u, Math.max(0, v - e)));
      const normal = times(cross(du, dv), turn), up: Vec = dot(normal, normal) > 1e-18 ? unit(normal) : [0, 1, 0];
      const sweep = (.54 * (grain(p, 27) - .5) + .22 * (next() - .5)) * (tail ? .65 : .38);
      const way = unit(add(unit(dv), times(unit(du), sweep)));
      if (p[0] > -.066 && p[1] < (meatHigh + meatTail - .004) / deerSize) continue; // real meat with its own hide
      this.tuft(next, p, up, way, length * .72, tail ? 0 : .78 + .22 * coat.shin(p), (tail ? coat.tail : coat.leg)(p, u));
      n++;
    }
  }

  /** Moves everything from the drawing to where the deer hangs. */
  hang(foot: Vec) {
    if (this.hung) return this;
    this.hung = true;
    const sn = Math.sin(DeerView.turn), cs = Math.cos(DeerView.turn), v = this.v;
    for (let k = 0; k < v.length; k += 8) {
      const x = v[k] * deerSize, z = v[k + 2] * deerSize, nx = v[k + 3], nz = v[k + 5];
      v[k] = x * cs + z * sn + foot[0]; v[k + 1] = v[k + 1] * deerSize + foot[1]; v[k + 2] = z * cs - x * sn + foot[2];
      v[k + 3] = nx * cs + nz * sn; v[k + 5] = nz * cs - nx * sn;
    }
    return this;
  }
}

/** One lower leg. Places on it are given from 0, where the real meat ends, to 1 at the hoof. */
class DeerLeg {
  static readonly around = 26;
  static readonly lines = 52;
  readonly side: number;
  readonly fore: boolean;
  readonly at: Surface;
  private readonly y0: number;
  private readonly y1: number;
  private readonly rows: number[] = [];
  constructor(n: number) {
    this.fore = n > 1;
    this.side = n % 2 ? -1 : 1;
    this.at = this.fore ? frontDrawn(this.side) : hindDrawn(this.side);
    [this.y0, this.y1] = this.fore ? [elbowDrawn - .006, .118] : [hindTop, 1.680];
    // Along the leg its height only grows or only falls: which row of the drawing lies at a place.
    const up = this.y1 > this.y0, against = this.at(.25, 1)[1] > this.at(.25, 0)[1] !== up;
    for (let i = 0; i <= 80; i++) {
      const y = lerp(this.y0, this.y1, i / 80);
      let [lo, hi] = against ? [1, 0] : [0, 1];
      for (let k = 0; k < 22; k++) { const m = (lo + hi) / 2; if (middleOf(this.at, m)[1] > y === up) hi = m; else lo = m; }
      this.rows.push(lo);
    }
  }
  get long() { return Math.abs(this.y1 - this.y0); }
  get first() { return this.rows[0]; }
  along(y: number) { return (y - this.y0) / (this.y1 - this.y0); }
  private row(s: number) { const t = clamp01(s) * 80, i = Math.min(79, Math.trunc(t)); return lerp(this.rows[i], this.rows[i + 1], t - i); }
  /** The middle of the leg at a place, also beyond the hoof. */
  core(s: number): Vec {
    const m = (q: number) => middleOf(this.at, this.row(q)), p = m(s);
    return s > 1 ? add(p, times(sub(m(1), m(.90)), (s - 1) / .10)) : p;
  }
  arm(u: number, s: number): Vec { const v = this.row(s); return sub(this.at(u, v), middleOf(this.at, v)); }
  /** Both ends, then evenly from 0 to 1 the middle and both half widths. */
  ovals() {
    return [this.y0, this.y1, ...Array.from({ length: 161 }, (_, n) => [...this.core(n / 160), this.arm(0, n / 160)[0], this.arm(.25, n / 160)[2]]).flat()];
  }
  hooves(s: DeerShape) { if (this.fore) s.hooves([.148, .104, this.side * .056], -1); else s.hooves([.034, 1.694, this.side * .125], 1); }

  /** The leg in its hide. The hair comes last, so that the faces before it can be touched. */
  coat(hair: boolean) {
    const s = new DeerShape(), { around, lines } = DeerLeg;
    s.skin(around, lines, (a, b) => this.at(a / around, b / lines), 0, (a, _, p) => coat.leg(p, a / around), true, () => [-1, 0, 0]);
    for (let n = 0; n < s.count; n++) s.v[n * 8 + 6] = gloss(.65 - .05 * coat.shin(s.place(n)));
    this.hooves(s);
    if (hair && !this.fore) {
      const near = this.side > 0;
      s.hair(near ? 520 : 420, this.at, near ? 52 : 50, .0145);
      s.hair(near ? 420 : 520, this.at, near ? 152 : 150, .0145, true);
    }
    return s;
  }

  /** What is below: near the body still some red muscle, which soon runs out into white sinews on pale bone. */
  bare() {
    const s = new DeerShape(), { fore } = this, { around } = DeerLeg, lines = DeerLeg.lines + 16, knee = 32;
    const ends = fore ? .40 : .24, joint = fore ? .50 : .36;
    const on = (a: number, b: number): Vec => {
      let v = b / lines;
      // The hidden thigh is one point of the surface. Use those rows on the bend,
      // so that the closing fan doesn't tilt the first visible normals.
      if (!fore && b < knee) v = lerp(Math.max(0, this.first - .030), knee / lines, b / knee);
      const p = this.at(a / around, v), m = middleOf(this.at, v), q = this.along(p[1]);
      let thin = Math.min(.95, lerp(.95, .70, ease((q - ends + .20) / .36)) + .12 * ease(1 - Math.abs(q - joint) / .10) + .20 * ease((q - .84) / .14));
      // Follow the thigh almost to the hide, then taper into the shin.
      if (!fore) thin = lerp(.986, thin, ease(q / .24));
      return add(m, times(sub(p, m), thin));
    };
    s.skin(around, lines, on, gloss(.32), (a, _, p) => {
      // The tendon behind the joint reaches up into the muscle. The finer cords
      // to either side turn with the leg and broaden again towards the ankle.
      const sn = Math.sin(a * TAU / around), cs = Math.cos(a * TAU / around), q = this.along(p[1]);
      const fibre = spot(sn * 4, q * 6, cs * 4), veil = spot(sn * 1.6, q * 3, cs * 1.6);
      const back = .5 - .5 * cs, ankle = ease((q - .78) / .17), tendon = ease((back - .69 + .06 * (veil - .5)) / .24);
      const cord = ease(1 - Math.abs(back - (.33 + .08 * q + .04 * (veil - .5))) / (.16 + .06 * ankle)), along = q - ends + .055 * (veil - .5);
      const muscle = mix(times([.13, .018, .024], .76 + .48 * fibre), [.32, .225, .26], .04 + .10 * veil);
      const shaft = mix([.245, .157, .153], [.505, .420, .375], .30 + .62 * fibre);
      const sinew = mix([.52, .478, .465], [.70, .65, .59], .48 * veil + .52 * fibre);
      const white = Math.max(tendon, .88 * cord) * ease((along + .17 + .035 * tendon) / .19);
      let flesh = mix(muscle, shaft, ease((along + .085) / .22));
      if (!fore && q < .24) {
        // Carry the wine colour and the pale tendon of the thigh across the junction.
        const rest = DeerOutline.rest(p), band = ease((rest[0] + .014 * (fibre - .5) - .217) / .067) * ease((.011 - rest[2]) / .033);
        const thigh = mix([.055, .009, .010], [.127, .020, .014], .64 * veil + .36 * fibre);
        flesh = mix(mix(thigh, [.53, .45, .39], .84 * band), flesh, ease(q / .24));
      }
      return times(mix(flesh, sinew, Math.max(white, .65 * ankle)), .90 + .16 * fibre - .12 * ease(1 - Math.abs(q - joint) / .075));
    }, true, () => [-1, 0, 0]);
    this.hooves(s);
    return s;
  }

  /** The part that is turned inside out: its milky inner side looks outwards and it gathers in folds. */
  cuff(edge: number, begun: number) {
    const s = new DeerShape(), rows = 15, { around } = DeerLeg, far = Math.min(.080, Math.max(.004, (edge - begun) * this.long));
    s.skin(around, rows, (a, b) => {
      const u = a / around, t = Math.min(1, b / (rows - 2)), q = edge + t * far / this.long, arm = this.arm(u, q), r = Math.max(1e-4, Math.sqrt(dot(arm, arm)));
      const sn = Math.sin(u * TAU * 3 + edge * 9), cs = Math.cos(u * TAU * 3 + edge * 9);
      const over = b === rows ? -.001 : b === rows - 1 ? .0010 : .0022 + .0085 * Math.sin(Math.PI * (.10 + .80 * t)) ** .7
        + Math.min(1, far / .03) * .0022 * Math.sin(t * 19 + sn * 1.6) * ease(t * 4) + .0016 * cs * t;
      return add(this.core(q), times(arm, (r + over) / r));
    }, gloss(.42), (_, b, p) => {
      if (b >= rows - 1) return [.055, .034, .021];
      const cloud = grain(p, 70), web = spot(p[0] * 210 + 9, p[1] * 210 + 9, p[2] * 210 + 9);
      return times(mix([.62, .515, .440], [.52, .300, .250], (cloud - .45) * 1.9), (.80 + .30 * web) * (b === 0 ? .6 : 1));
    }, true, () => [-1, 0, 0]);
    return s;
  }
}

/** What C# says about a leg: how far its hide is down, and how brown the fire has made it. */
type LegState = {
  upper: number; lower: number; cut: number; going: number; goingLow: number;
  /** Sixtieths of a second since a stocking came off, or -1; above 0 it turns to one side and was the upper one. */
  age: number; turn: number;
  shade: number; glaze: number; flesh: number;
};

/** Builds the parts for the renderer and keeps those that do not change. */
class DeerView {
  static readonly turn = .50;
  static readonly tag = 5;
  private readonly made = new Map<number, DeerShape>();
  private readonly parts: { coat: DeerShape; along: number[]; bare: DeerShape }[] = [];
  private foot?: Vec;

  /** One record from C#: the tag, where the deer hangs, the part and, for a leg, its state. */
  build(data: Float32Array) {
    const foot: Vec = [data[1], data[2], data[3]], part = data[4];
    // What was prepared waits for its place. Only a deer that hangs elsewhere is made again.
    if (this.foot && foot.some((t, n) => t !== this.foot![n])) { this.made.clear(); this.parts.length = 0; }
    this.foot = foot;
    if (part < DeerPart.Leg) return DeerView.pack(this.still(part).hang(foot));
    const [upper, lower, cut, going, goingLow, age, turn, shade, glaze, flesh] = data.subarray(5);
    const state: LegState = { upper, lower, cut, going, goingLow, age, turn, shade, glaze, flesh };
    return DeerView.pack(this.leg(part - DeerPart.Leg, state), state.shade > 0 ? this.roast(part - DeerPart.Leg, state) : undefined);
  }
  private static pack(s: Lot, change?: (v: Float32Array, c: Float32Array) => void) {
    const vertices = new Float32Array(s.v), colors = new Float32Array(s.c);
    change?.(vertices, colors);
    return { vertexCapacity: vertices.length / 8, vertices, colors, indices: new Uint32Array(s.i), tinted: true };
  }
  /** Made while the game itself is still loading. */
  prepare() { for (let n = 0; n < DeerPart.Leg; n++) this.still(n); for (let n = 0; n < 4; n++) this.limb(n); }

  private still(part: DeerPart) {
    let s = this.made.get(part);
    if (!s) this.made.set(part, s = DeerView.draw(part));
    return s;
  }
  private limb(n: number) {
    return this.parts[n] ??= (() => {
      const leg = deer.leg(n), coat = leg.coat(true), bare = leg.bare();
      const along = Array.from({ length: coat.count }, (_, k) => leg.along(coat.v[k * 8 + 1]));
      return { coat, along, bare };
    })();
  }

  /** The hide that is still on, the bare leg below it, the cuff and what falls. */
  private leg(n: number, { upper, lower, cut, going, goingLow, age, turn }: LegState): Lot {
    const { coat, along, bare } = this.limb(n), leg = deer.leg(n), foot = this.foot!;
    coat.hang(foot); bare.hang(foot);
    if (upper === 0 && cut === 1 && age < 0) return coat;
    const s: Lot = { v: bare.v.slice(), i: bare.i.slice(), c: bare.c.slice() }, place = new Int32Array(along.length).fill(-1);
    const own = (k: number) => {
      if (place[k] < 0) { place[k] = s.v.length / 8; for (let j = 0; j < 8; j++) s.v.push(coat.v[k * 8 + j]); for (let j = 0; j < 4; j++) s.c.push(coat.c[k * 4 + j]); }
      return place[k];
    };
    const low = cut < 1 ? lower > cut ? lower : cut + .010 : 1;
    for (let k = 0; k < coat.i.length; k += 3) {
      const p = along[coat.i[k]], q = along[coat.i[k + 1]], r = along[coat.i[k + 2]], q0 = Math.min(p, q, r), q1 = Math.max(p, q, r);
      if (q0 > 1.004) continue; // the hoof is drawn with the bare leg
      if (upper < cut && q0 >= upper && (cut === 1 || q1 <= cut) || cut < 1 && lower < 1 && q0 >= low) for (let j = 0; j < 3; j++) s.i.push(own(coat.i[k + j]));
    }
    const join = (edge: number, begun: number, drop = -1, spin = 0) => {
      const m = leg.cuff(edge, begun), from = s.v.length / 8, t = drop / 60;
      m.hang(foot);
      if (drop >= 0) {
        const mid: Vec = [0, 0, 0], sn = Math.sin(spin * t), cs = Math.cos(spin * t);
        for (let k = 0; k < m.v.length; k++) if (k % 8 < 3) mid[k % 8] += m.v[k] / m.count;
        for (let k = 0; k < m.v.length; k += 8) {
          const y = m.v[k + 1] - mid[1], z = m.v[k + 2] - mid[2], ny = m.v[k + 4], nz = m.v[k + 5];
          m.v[k] += .02 * t; m.v[k + 1] = y * cs - z * sn + mid[1] - .25 * t - 4.905 * t * t; m.v[k + 2] = y * sn + z * cs + mid[2] + .10 * t;
          m.v[k + 4] = ny * cs - nz * sn; m.v[k + 5] = ny * sn + nz * cs;
        }
      }
      for (const value of m.v) s.v.push(value);
      for (const value of m.c) s.c.push(value);
      for (const k of m.i) s.i.push(from + k);
    };
    if (going && upper < cut) join(upper, 0);
    if (goingLow && lower < 1) join(lower, cut);
    if (age >= 0) { if (turn > 0) join(cut, 0, age, turn); else join(1, cut, age, turn); }
    return s;
  }

  /** The leg after a while on the spit. The heat comes from C#; here it only becomes colour, gloss and a tighter joint. */
  private roast(n: number, { shade, glaze, flesh }: LegState) {
    const leg = deer.leg(n), foot = this.foot!, sn = Math.sin(DeerView.turn), cs = Math.cos(DeerView.turn);
    const world = (s: number): Vec => { const [x, y, z] = times(leg.core(s), deerSize); return [x * cs + z * sn + foot[0], y + foot[1], z * cs - x * sn + foot[2]]; };
    const root = world(0), along = sub(world(1), root), scale = 1 / Math.max(.00001, dot(along, along)), tangent = unit(sub(world(.17), root));
    return (v: Float32Array, c: Float32Array) => {
      for (let k = 0; k < v.length / 8; k++) {
        const at = k * 8, tint = k * 4, p: Vec = [v[at], v[at + 1], v[at + 2]], delta = sub(p, root), u = clamp01(dot(delta, along) * scale);
        // Only the foreleg has an open ring. The hind leg already closes inside
        // the thigh. Keep its full width and smooth normals on the spit.
        const depth = leg.fore ? dot(delta, tangent) : delta[1], socket = clamp01(1 - depth / .042), off = sub(delta, times(tangent, depth));
        const noise = grain(p, 110), amount = Math.min(1, shade * (.132 + .040 * u));
        let pos = p;
        if (flesh) {
          const fade = clamp01(1 - depth / .082);
          // Overlap the shoulder with a gently uneven lip.
          if (leg.fore) pos = add(sub(p, times(tangent, .011 * socket * socket + .009 * (noise - .5) * fade)), times(off, .16 * fade * clamp01(depth / .019) - .24 * socket * socket));
          // Continue the same grain as the thigh. Compress only the far shin to
          // stay below the red channel's limit.
          const [x, y, z] = sub(pos, foot), rest: Vec = [y - meatHigh, x * sn + z * cs, x * cs - z * sn - meatAcross];
          if (!leg.fore && rest[0] > .33) { const over = rest[0] - .33; rest[0] = .33 + over / (1 + 12 * over); }
          const toe = clamp01((u - .86) / .07), crust = lerp(Math.max(.70 * amount, glaze / 12), 1.65 * amount, 1 - fade);
          // The flesh material finds its place in the uncut deer in these colours.
          c.set([clamp01(.6875 + .75 * rest[0]), clamp01(.5 + rest[1] / .48), clamp01(.89 + .625 * rest[2]), .49 * amount], tint);
          v.set(pos, at);
          v[at + 6] = 8 + lerp(crust * (.82 + .36 * noise), 4, toe); v[at + 7] = -toe;
          continue;
        }
        if (leg.fore) pos = sub(p, times(add(times(tangent, .017), times(off, .26)), socket * socket));
        const colour: Vec = u > .93 ? [.008, .005, .004] : mix(times([.165, .052, .017], .50 + .78 * noise), [.018, .009, .004], .94 * u + .32 * (noise - .53));
        for (let j = 0; j < 3; j++) c[tint + j] = clamp01(lerp(c[tint + j], colour[j], amount));
        v.set(pos, at);
        v[at + 6] = lerp(v[at + 6], 18.27 + .14 * u, amount);
      }
    };
  }

  /** A part that never changes its shape, as it was drawn. */
  private static draw(part: DeerPart) {
    const s = new DeerShape(), back = (): Vec => [-1, 0, 0];
    switch (part) {
      case DeerPart.Body: this.core(s); break;
      case DeerPart.Tail:
        s.skin(20, 14, (a, b) => tailShape(a / 20, b / 14), 0, (a, _, p) => coat.tail(p, a / 20), true, back);
        for (let n = 0; n < s.count; n++) s.v[n * 8 + 6] = gloss(.65 - .05 * coat.shin(s.place(n)));
        break;
      case DeerPart.Loop: case DeerPart.LoopFar: {
        const side = part === DeerPart.Loop ? 1 : -1; // the sinews by which it hangs
        const tendon = loft([-.026, 1.375, side * .111, .010, .008], [-.047, 1.414, side * .114, .007, .006], [-.060, 1.448, side * .117, .0045, .005],
          [-.040, 1.493, side * .120, .005, .004], [-.006, 1.539, side * .122, .006, .004]);
        s.skin(12, 20, (a, b) => tendon(a / 12, b / 20), gloss(.46), (_, _b, p) => mix(coat.body(p), [.28, .199, .123], .35), true, back);
        break;
      }
      case DeerPart.TailCoat: s.hair(200, tailShape, 84, .015); break;
      case DeerPart.TailCoatFar: s.hair(90, tailShape, 184, .015, true); break;
      case DeerPart.Head: this.muzzle(s); break;
      case DeerPart.Horn: case DeerPart.HornFar: this.antler(s, part === DeerPart.Horn ? 1 : -1); break;
      case DeerPart.Eye: case DeerPart.EyeFar: this.eye(s, part === DeerPart.Eye ? 1 : -1); break;
      case DeerPart.Ear: case DeerPart.EarFar: this.ear(s, part === DeerPart.Ear ? 1 : -1); break;
    }
    return s;
  }

  /** Dark flesh inside the chest: a hole in the whole deer does not show that it is hollow. */
  private static core(s: DeerShape) {
    const end = down(trunkShape, .640), { outline } = deer;
    const chest = (u: number, v: number) => { const p = trunkShape(u, v * end), shut = ease((v - .94) / .06); return shut > 0 ? blend(p, middleOf(trunkShape, v * end), shut * .98) : p; };
    const sunk = (p: Vec): Vec => {
      const x = p[1] * deerSize - meatHigh, off = .007 - Math.min(x - meatFront, meatTail - x);
      if (off >= 0) return p;
      const middle: Vec = [(outline.centre(x) + meatAcross) / deerSize, p[1], 0], way = sub(p, middle), far = Math.sqrt(dot(way, way));
      return sub(p, times(way, Math.min(far * .8, .052 * ease(-off / .014) / deerSize) / far));
    };
    s.skin(56, 60, (a, b) => sunk(chest(a / 56, b / 60)), gloss(.72), (a, b) => {
      const raw = chest(a / 56, b / 60), fine = grain(raw, 156), fog = spot(raw[0] * 53, raw[1] * 200, raw[2] * 65);
      return mix(mix([.060, .006, .008], [.150, .028, .025], .6 * fog + .4 * fine), [.30, .17, .16], .30 * ease((fog - .45) / .4));
    }, true, () => [-1, 0, 0]);
    // The wall of the open hip meets the muscle.
    for (let i = 0; i < s.i.length; i += 3) if (s.v[s.i[i] * 8 + 1] * deerSize > meatHigh + .005) for (let j = 0; j < 3; j++) {
      const n = s.i[i + j], [x, y, z] = s.place(n), c = mix([.044, .005, .009], [.139, .020, .023], spot(x * 170, y * 55, z * 100));
      for (let k = 0; k < 3; k++) s.c[n * 4 + k] = c[k];
    }
  }

  private static muzzle(s: DeerShape) {
    const from = down(skullShape, (meatHigh + meatFront) / deerSize + .008);
    s.skin(40, 26, (a, b) => {
      const v = from + (1 - from) * b / 26, p = skullShape(a / 40, v), m = middleOf(skullShape, v);
      return add(m, times(sub(p, m), b === 0 ? .5 : 1 + .13 * ease((p[1] - .040) / .020)));
    }, 0, (_, _b, p) => coat.head(p), true, () => [-1, 0, 0]);
    for (let n = 0; n < s.count; n++) s.v[n * 8 + 6] = gloss(.25 + .38 * ease((s.c[n * 4] - .026) / .17)); // wet where it is black
  }

  /** The eye follows the cheek. The cornea reflects the lamps, while the lids remain matte. */
  private static eye(s: DeerShape, side: number) {
    const at = (q: number, t: number): Vec => {
      const ex = q * 1.08, x = -.046 + ex * .025, y = .196 + .0035 * ex * ex + t * .0205, v = down(skullShape, y), a = skullShape(0, v), b = skullShape(.5, v);
      const u = Math.acos(Math.min(1, Math.max(-1, (x - (a[0] + b[0]) / 2) / ((a[0] - b[0]) / 2)))) / TAU;
      let out = unit(cross(sub(skullShape(u + .004, v), skullShape(u - .004, v)), sub(skullShape(u, v + .004), skullShape(u, v - .004))));
      if (out[2] < 0) out = times(out, -1);
      // A continuous dome across the pupil for a small, moving highlight.
      const dome = Math.max(0, 1 - q * q - t * t), p = add(skullShape(u, v), times(out, .0030 + .0068 * dome * dome));
      return [p[0], p[1], p[2] * side];
    };
    const opening = (t: number, sn: number) => t * (1 + .31 * Math.abs(sn));
    s.skin(22, 16, (a, b) => { const t = b / 16, w = a * TAU / 22; return at(Math.cos(w) * t, Math.sin(w) * t); }, 0, (a, b, p) => {
      const sn = Math.sin(a * TAU / 22), cs = Math.cos(a * TAU / 22), t = b / 16, d = opening(t, sn);
      const pupil = ease((.40 - t * (1 + 1.5 * Math.abs(cs))) / .10);
      const iris = mix([.022, .010, .005], [.005, .004, .004], Math.max(pupil, ease((d - .49) / .14)));
      const lid = mix([.009, .006, .004], [.041, .019, .009], ease((d - .75) / .26));
      return mix(iris, times(lid, .81 + .41 * grain(p, 180)), ease((d - .62) / .08));
    }, true, () => [-.3, 0, side]);
    // Wet up to the lid, independently of pigment.
    for (let n = 0; n < s.count; n++) s.v[n * 8 + 6] = gloss(.24 + .43 * ease((opening(Math.trunc(n / 23) / 16, Math.sin(n % 23 * TAU / 22)) - .61) / .13));
  }

  /** An ear stands out behind the antler, its open side to the front. */
  private static ear(s: DeerShape, side: number) {
    const root: Vec = [-.062, .288, side * .044], way = unit([-.74, .20, side * .36]), front = unit([-.40, -.42, side * .80]);
    const open = unit(sub(front, times(way, dot(front, way)))), over = cross(way, open), shade = coat.head([-.03, .27, 0]);
    const at = (q: number, t: number, back: number): Vec => {
      const wide = .029 * Math.max(0, Math.sin(Math.PI * (.10 + .90 * t) ** .72)) ** .62 * (.34 + .66 * ease(t / .34)); // a narrow stalk
      const p = add(add(add(root, times(way, .118 * t)), times(over, q * wide)), times(open, .55 * wide * q * q - back - .010 * t * t));
      return [p[0], p[1] - .016 * t * t, p[2]];
    };
    s.skin(14, 20, (a, b) => at(a / 7 - 1, b / 20, 0), gloss(.64), (a, b) => {
      const u = a / 7 - 1, v = b / 20, tuft = spot(7 * u + 1.7 * u * v, 3 * v, 2), trim = Math.max(ease((Math.abs(u) - .68) / .23), ease((v - .81) / .14));
      return mix(mix([.265, .137, .078], [.735, .658, .544], .31 + .75 * tuft), [.034, .019, .011], trim);
    }, false, () => open);
    s.skin(14, 20, (a, b) => at(a / 7 - 1, b / 20, .0007), gloss(.72), (_, _b, p) => times(shade, .55 + .8 * grain(p, 190)), false, () => times(open, -1));
    // A paper-thin ear can face the camera even at the very edge. The material
    // finds its border in the second texture coordinate.
    for (let n = 0; n < s.count; n++) { const k = n % 315; s.v[n * 8 + 7] = -3 - Math.max(Math.abs(k % 15 - 7) / 7, Math.trunc(k / 15) / 20); }
  }

  /** Thin antlers that sweep back, each with two tines. */
  private static antler(s: DeerShape, side: number) {
    const sweep = (thick: number, thin: number, ...points: Vec[]) => {
      const way = points.map(([x, y, z]): Vec => [x, y, side * z]), last = way.length - 1, steps = last * 7;
      const at = (t: number): Vec => {
        t = Math.min(last - 1e-4, Math.max(0, t));
        const i = Math.trunc(t), f = way[Math.max(0, i - 1)], g = way[i], h = way[i + 1], j = way[Math.min(last, i + 2)];
        t -= i;
        return [0, 1, 2].map(n => g[n] + .5 * t * (h[n] - f[n] + t * (2 * f[n] - 5 * g[n] + 4 * h[n] - j[n] + t * (3 * (g[n] - h[n]) + j[n] - f[n])))) as Vec;
      };
      s.skin(12, steps, (a, b) => {
        const t = b / 7, m = at(t), along = unit(sub(at(t + .05), at(t - .05))), u = unit(cross(along, [.2, .3, 1])), w = cross(along, u);
        const sn = Math.sin(a * TAU / 12), cs = Math.cos(a * TAU / 12);
        const wide = lerp(thick, thin, b / steps) * (b === steps ? .1 : 1) * (1 + .22 * (spot(cs * 2 + m[0] * 30, sn * 2 + m[1] * 30, t * 1.5 + m[2] * 30) - .5));
        return add(m, times(add(times(u, cs), times(w, sn)), wide));
      }, gloss(.62), (_, b, p) => mix(times([.108, .055, .027], .59 + .76 * grain(p, 260)), [.62, .54, .414], ease((b / steps - .66) / .29)),
      true, p => sub(p, at(way.length / 2 - .5)));
    };
    sweep(.0092, .0028, [-.066, .238, .022], [-.108, .262, .040], [-.165, .270, .072], [-.222, .246, .096], [-.268, .196, .102]);
    sweep(.0062, .0022, [-.100, .258, .037], [-.122, .222, .042], [-.152, .184, .043]);
    sweep(.0056, .0020, [-.196, .262, .086], [-.226, .286, .104], [-.264, .292, .116]);
    for (let n = 0; n < s.count; n++) s.v[n * 8 + 7] = -2;
  }

  /** Plain faces of a part in the place where it is drawn. A leg comes without its hair. */
  static faces(part: number, foot: Vec) {
    const s = part < DeerPart.Leg ? this.draw(part) : deer.leg(part - DeerPart.Leg).coat(false);
    s.hang(foot);
    return s;
  }
}

/** What C# asks for. It fills the grid from the outlines and never sees how the deer looks. */
class DeerRules {
  private faced?: { part: number; shape: DeerShape };

  /** Matches Outline in WebDeer.cs. */
  outline(which: number): ArrayLike<number> {
    const { outline } = deer;
    return [outline.trunk, outline.thigh, outline.shoulder, outline.legBones, outline.shoulderBones, outline.anchors][which]
      ?? (which === 6 ? this.shank() : deer.leg(which - 7).ovals());
  }
  /** Asked twice for a part: first how much there is, then for the numbers. */
  faces(part: number, foot: Vec) {
    if (this.faced?.part === part) { const { shape } = this.faced; this.faced = undefined; return shape; }
    const shape = DeerView.faces(part, foot);
    this.faced = { part, shape };
    return shape;
  }
  pigment(x: number, y: number, z: number) { return deer.hide.pigment(x, y, z); }
  nap(x: number, y: number, z: number) { return deer.hide.nap(x, y, z); }

  /** The drawn end of the near hind leg as balls, so that it lies on things like the meat. */
  private shank() {
    const hind = hindShape(1), all: number[] = [], rows = Array.from({ length: 401 }, (_, n) => n / 400).sort((a, b) => hind(0, a)[1] - hind(0, b)[1]);
    let last = -9;
    for (const v of rows) {
      const [a, b, c, d] = [0, .5, .25, .75].map(u => hind(u, v)), m = half(half(a, b), half(c, d));
      if (m[1] < hindTop || m[1] - last < .028) continue;
      last = m[1];
      all.push(...m, Math.min(Math.hypot(...sub(a, b)), Math.hypot(...sub(c, d))) / 2 * deerSize);
    }
    return all;
  }
}

/** What both threads know about the deer. Each makes only what it asks for. */
const deer = {
  legs: [] as DeerLeg[],
  leg(n: number) { return this.legs[n] ??= new DeerLeg(n); },
  get outline() { const value = new DeerOutline(); Object.defineProperty(this, 'outline', { value }); return value; },
  get hide() { const value = new DeerHide(this.outline); Object.defineProperty(this, 'hide', { value }); return value; },
};
