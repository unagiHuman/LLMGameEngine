// The four woods. What lies about differs, and so do the ways to a fire, yet each holds all that the campfire and
// every rig and oven need. Woods 2 and 4 have long leaves, 3 and 4 small stones: see MeatWildSite.cs.
// `web/craft-check.mjs` plays all of it through in each of them.
interface Woods {
  name: string;
  litter: string; // what burns first
  hello: string;
  ways: FireWay[];
  worn: number; // how round the water or the frost has left the stones
  longLeaf: boolean; smallStones: boolean;
  at: Record<string, [number, number]>; // where things lie, in metres from the middle of the clearing
}
const wayThings: Record<FireWay, string[]> = { bow: ['twine', 'bow', 'spindle', 'press'], hand: ['stalk'], stone: ['flint', 'pyrite'], lens: ['lens'] };
const wayOffers: Record<FireWay, { first: string; shine: string[]; say: string }> = {
  bow: { first: 'fibre', shine: ['fibre', 'bow'], say: '弓ぎり：繊維で縄を作り、弓で棒を回す' },
  hand: { first: 'billet', shine: ['billet', 'stalk'], say: '手回し：丸太を割り、茎を両手でもむ' },
  stone: { first: 'flint', shine: ['flint', 'pyrite', 'pad'], say: '石：黒い石と金色の石を打ち合わせる' },
  lens: { first: 'lens', shine: ['lens', 'pad'], say: 'レンズ：夕日を 1 点に集める' },
};
const craftWoods: Woods[] = [
  { name: '雑木林', litter: '枯れ葉', hello: '雑木林。広い葉と、つる、丸い石がある', ways: ['bow', 'hand', 'lens'], worn: 0, longLeaf: false, smallStones: false,
    at: {
      stone0: [-.27, -.29], stone1: [-.13, -.34], stone2: [0, -.28], stone3: [.13, -.35], stone4: [.25, -.28], stone5: [.37, -.35],
      leaves: [.44, -.13], twigs0: [.42, .02], twigs1: [.45, .11], wood0: [.43, .20], wood1: [.46, .265], wood2: [.42, .33],
      halfA: [.66, .12], stalk: [-.02, -.47], pad: [.62, .36], lens: [.60, .48],
    } },
  { name: '沢ぞいの森', litter: '枯れ草', hello: '沢ぞいの森。枯れ草と、水でまるくなった石がある', ways: ['hand', 'stone', 'lens'], worn: .17, longLeaf: true, smallStones: false,
    at: {
      stone0: [.42, -.20], stone1: [.56, -.15], stone2: [.43, -.05], stone3: [.58, .00], stone4: [.44, .10], stone5: [.58, .15],
      leaves: [-.25, -.29], twigs0: [-.02, -.33], twigs1: [.23, -.33], wood0: [-.10, -.45], wood1: [.17, -.45], wood2: [.43, -.38],
      halfA: [.71, .28], stalk: [-.20, .43], pad: [.31, .49], pyrite: [.41, .45], flint: [.43, .53], lens: [.60, .42],
    } },
  { name: '岩場の松林', litter: '松葉', hello: '岩場の松林。松葉と松ぼっくり、角ばった石がある', ways: ['bow', 'stone', 'lens'], worn: -.07, longLeaf: false, smallStones: true,
    at: {
      stone0: [-.34, -.32], stone1: [-.21, -.41], stone2: [.28, -.22], stone3: [.42, -.31], stone4: [.43, -.16], stone5: [.18, -.42],
      leaves: [-.03, -.34], twigs0: [.62, -.07], twigs1: [.64, .02], wood0: [.37, .03], wood1: [.39, .10], wood2: [.36, .17],
      halfA: [.66, .20], pad: [.58, .33], pyrite: [.69, .35], flint: [.67, .43], lens: [.58, .48],
    } },
  { name: '白樺の林', litter: '白樺の落ち葉', hello: '白樺の林。白い樹皮と、長い葉、小さめの石がある', ways: ['bow', 'hand', 'stone'], worn: .05, longLeaf: true, smallStones: true,
    at: {
      stone0: [-.30, -.27], stone1: [-.17, -.33], stone2: [-.04, -.28], stone3: [.10, -.34], stone4: [.24, -.28], stone5: [.38, -.36],
      leaves: [.43, .07], twigs0: [.45, .18], twigs1: [.42, .27], wood0: [.44, -.21], wood1: [.47, -.14], wood2: [.43, -.07],
      halfA: [.64, -.02], stalk: [-.02, -.47], pad: [.60, .33], pyrite: [.69, .33], flint: [.66, .42],
    } },
];

const woodParts = {
  /** What lies on the ground and takes the first flame. */
  litter(woods: number) {
    const s = new CraftShape(), r = craftRandom(5 + woods), spread = (most: number): [number, number, number] => { const a = TAU * r(), d = most * Math.sqrt(r()); return [Math.cos(a) * d, Math.sin(a) * d, d / most]; };
    if (woods === 1) for (let n = 0; n < 130; n++) { // a wisp of dry grass, most of it lying one way
      const [x, z, off] = spread(.075), turn = .5 * (r() - .5) + (r() < .3 ? 1.2 : 0), long = .09 + .07 * r(), c = Math.cos(turn), q = Math.sin(turn), h = .004 + .034 * (1 - off * off) * r(), bow = .010 + .016 * r(), by = .030 * (r() - .5);
      s.rod(Array.from({ length: 6 }, (_, k): Vec => { const t = k / 5 - .5, side = by * 4 * t * t; return [x + c * t * long - q * side, h + bow * (1 - 4 * t * t), z + q * t * long + c * side]; }), t => .0016 * (1.1 - .7 * t), 4, Stuff.Dead, { cap: -1 as Stuff, flat: .6 });
    } else if (woods === 2) {
      for (let n = 0; n < 210; n++) { // needles, in pairs from one foot
        const [x, z, off] = spread(.085), turn = TAU * r(), h = .003 + .030 * (1 - off * off) * r(), rise = .012 * (r() - .3);
        for (const fork of [-.06, .06]) s.rod([0, .5, 1].map((t): Vec => [x + Math.cos(turn + fork) * .062 * t, h + rise * t + .003 * Math.sin(t * 3), z + Math.sin(turn + fork) * .062 * t]), () => .0010, 3, Stuff.Dead, { cap: -1 as Stuff });
      }
      for (const [x, z, a] of [[.055, .040, .4], [-.050, .055, 2.0], [.010, -.060, 4.1]]) woodParts.cone(s, [x, .022, z], a);
    } else for (let n = 0; n < (woods ? 130 : 90); n++) { // leaves: broad ones, or the small ones of the birch
      const [x, z, off] = spread(.090), h = .003 + .034 * (1 - (off * .95) ** 2) * r(), k = woods ? .60 : 1;
      s.leaf([x, h, z], TAU * r(), (.050 + .035 * r()) * k, (.013 + .010 * r()) * (woods ? .85 : 1), .6 + 1.2 * r(), r(), Stuff.Dead, .5 * (r() - .5));
    }
    return s.upload();
  },
  cone(s: CraftShape, at: Vec, turn: number) {
    const way: Vec = [Math.cos(turn), .12, Math.sin(turn)], axis = unit(way), side = unit(cross(axis, [0, 1, 0])), up = cross(side, axis);
    for (let n = 0; n < 46; n++) {
      const t = n / 45, a = n * 2.4, w = .019 * Math.sin(Math.PI * (.12 + .80 * t)) ** .8, out = add(times(side, Math.cos(a)), times(up, Math.sin(a)));
      const foot = add(at, add(times(axis, (t - .5) * .046), times(out, w * .45))), tip = add(at, add(times(axis, (t - .5) * .046 + .006), times(out, w)));
      s.rod([foot, blend(foot, tip, .6), tip], q => .0020 + .0026 * q, 5, Stuff.Pole, { flat: .7, cap: Stuff.Pole });
    }
  },
  /** Living leaves for wrapping: broad ones, or long blades with veins that run along them. */
  green(long: boolean) {
    if (!long) return craftParts.bigLeaves();
    const s = new CraftShape(), r = craftRandom(37);
    for (let n = 0; n < 9; n++) s.leaf([.03 * (r() - .5), .005 + .005 * n, .05 * (n % 3 - 1) + .012 * (r() - .5)], .22 * (r() - .5), .33 + .04 * r(), .030, .5, .4 + .3 * r(), Stuff.Leaf);
    return s.upload();
  },
};
