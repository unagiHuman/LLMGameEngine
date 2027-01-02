// The yard in the evening: tools and materials lie about at their real size and are used by hand until a fire burns.
// It runs beside the game on the page. While it is open, its camera and its things replace those of the old
// workshop in the picture; at the end the fire is handed to the game (WebCampfire.cs) and everything goes on there.
type Look = { eye: Vec; right: Vec; up: Vec; way: Vec };
type Thing = {
  id: string; name: string; slot: number; upload: MeshUpload; home: Vec; at: Vec; to: Vec;
  yaw: number; roll: number; lean: number; toYaw: number; size: Vec; near: number; shown: boolean; placed: boolean; fresh: boolean;
};
type Puff = { at: Vec; way: Vec; age: number; life: number; size: number; thick: number; seed: number };

class CraftYard {
  static readonly middle: Vec = [1.16, -.189, -.28];
  private static readonly work: Vec = [0, 0, .30];
  private static readonly lensX = 1.9936;
  private static readonly lensY = 3.5442;
  private static readonly first = -900000; // mesh slots of this yard; the guides of the game use small negative ones
  private static readonly material = 40;

  active = false;
  /** The camera of the player goes about, see studio.ts: everything here stands still and follows the eye of the game. */
  posing = 0; // how far the eye is from what it looks at
  photo?: (text: string, from: Pose) => void;
  fire = new FireCraft();
  /** How much of the evening is left, 1..0. */
  dusk = 1;
  /** Set by the page that runs the game. */
  send?: SendCommand;
  cancel?: () => void;

  private readonly things = new Map<string, Thing>();
  private readonly nest = craftParts.nest();
  private readonly twine = craftParts.twine();
  private readonly root = document.getElementById('craft')!;
  private readonly rig: CraftRig;
  private readonly oven: CraftOven;
  /** The yard without recipes, see craft-free.ts. Its button stands beside the one that makes a fire; with ?free=1 there is no other. */
  private free?: FreeCraft;
  private guide?: FreeGuide;
  private readonly always = new URLSearchParams(location.search).get('free') === '1';
  private readonly choice = document.getElementById('craftFree') as HTMLButtonElement;
  private readonly tend = document.getElementById('craftTend') as HTMLButtonElement;
  private inPit = { state: 0, half: [0, 0, 0] as Vec, bottom: 0 };
  private usesOven = false; // whose hand it is
  private readonly levels = new Map<string, number>();
  private handed = false; // the game has the fire
  private gone = false; // its own yard has been used; it may look different now
  private ids: Record<string, number> = {}; // materials of the game by name
  private readonly more = document.getElementById('craftMore') as HTMLButtonElement;
  private readonly hint = document.getElementById('craftHint')!;
  private readonly back = document.getElementById('craftBack') as HTMLButtonElement;
  private readonly show = document.getElementById('craftShow') as HTMLButtonElement;
  private readonly cook = document.getElementById('craftCook') as HTMLButtonElement;
  private readonly hand = document.getElementById('craftHand')!;
  private readonly lungs = document.getElementById('craftAir')!;
  private readonly sound: CraftSound;
  private readonly taught: Set<string>;
  private old = 0; // the slot of the game's own yard
  private noise = 3;
  private look?: Look;
  private from?: { look: Look; t: number };
  private leaving = 0;
  private pointer?: { id: number; x: number; y: number; downX: number; downY: number; moved: number; last: Vec; fall: number };
  private held?: { thing: Thing; off: Vec };
  private grip?: number;
  private clock = 0;
  private before = 0;
  private quiet = 0; // seconds without a hand on anything
  private asked = false;
  private shown = '';
  private shape = { fluff: -1, twine: -1, notch: -1, heat: -1, dust: -1, burnt: -1 };
  private said = '';
  private sayUntil = 0;
  private knife: Vec = [0, 0, 0];
  private cleft = 0;
  private carried = 0;
  private strokes = 0;
  private rolled = 0; // metres the palms have rubbed since the last picture
  private blow = { y: 0, x: 0, at: 0, done: false }; // where this stroke of the flint began
  private flint: Vec = [0, 0, 0];
  private lensFrom = { x: 0, high: 0, px: 0, py: 0 };
  private sun: Vec = [0, 1, 0];
  private puffs: Puff[] = [];
  private chips: { at: Vec; way: Vec; yaw: number; age: number; kind: number }[] = [];
  private wisp = 0;
  private transforms = new Float32Array(0);
  private lights = new Float32Array(0);
  private view = new Float32Array(56);
  private readonly air = { vertices: new Float32Array(90 * 4 * 8), colors: new Float32Array(90 * 4 * 4), indices: new Uint32Array(90 * 6), count: 0 };
  private extra = new Map<string, number>(); // the slots of other meshes

  constructor(private readonly canvas: HTMLCanvasElement, private readonly upload: (slot: number, mesh: MeshUpload) => void,
              private readonly define: (noise: number) => void, context: () => AudioContext | undefined) {
    this.sound = new CraftSound(context);
    let known: string[] = [];
    try { known = JSON.parse(localStorage.getItem('wild-craft') ?? '[]'); } catch { /* storage is closed */ }
    this.taught = new Set(known);
    for (let n = 0; n < 90; n++) this.air.indices.set([n * 4, n * 4 + 1, n * 4 + 2, n * 4, n * 4 + 2, n * 4 + 3], n * 6);
    this.back.onclick = () => this.goBack();
    this.tend.onclick = () => this.attend();
    const bench: RigBench = {
      ground: (x, y, high) => this.ground(x, y, high), onScreen: p => this.onScreen(p), rubbed: (a, t) => this.rubbed(a, t), knock: (a, b, c) => this.sound.knock(a, b, c),
      speak: t => this.speak(t), learnt: w => this.learnt(w), chip: at => this.chip(at), draw: (...a) => this.paintRig(...a),
    };
    this.rig = new CraftRig(bench);
    this.oven = new CraftOven(bench, {
      crumb: (at, way, glowing) => this.crumb(at, way, glowing), steam: at => this.steam(at),
      finished: what => { this.leaveSoon = what === 'buried' ? 128 : 256; this.leaveAt = this.clock + (what === 'buried' ? 1.1 : .9); },
      pitBegins: () => this.toRim(),
    });
    this.show.onclick = () => { if (this.free) this.free.help(); else { this.asked = true; this.quiet = 9; } };
    this.cook.onclick = () => this.free ? this.free.game ? this.part() : this.handOver(512) : this.handOver(this.rig.done === 'pole' ? 8 : 0);
    this.more.onclick = () => {
      if (this.free) { const g = this.free.game; this.free.reset(); if (g) this.free.bring(g.half, g.body.mass); }
      else if (this.rigged) { this.rig.reset(); this.emptyPit(); } else return this.handOver(4);
      this.sound.knock(420, .2, .5);
    };
    this.choice.onclick = () => { if (this.active || !this.wanted || !this.look) return; this.choose(bench); this.open(); };
    document.getElementById('craftPhoto')!.onclick = () => {
      const k = this.look; if (!k) return;
      const far = this.free?.eye.far ?? 1.1, to = add(k.eye, times(k.way, far));
      this.photo?.(this.free ? '森にある物で、焼く台を組んだ #ワイルドクッキング' : '森で火を起こす #ワイルドクッキング', [Math.atan2(-k.way[0], -k.way[2]), Math.asin(-k.way[1]), far, to[0], to[1], to[2]]);
    };
    this.twoFingers();
    if (this.always) this.choose(bench);
    this.oven.blocked = () => this.rig.under !== 'none' ? '先に、作りかけの台を「台をほどく」で戻そう' : '';
    this.rig.blocked = () => this.oven.begun !== 'none' ? '先に、作ったものを「元に戻す」で片づけよう' : '';
    this.attach();
  }

  /** From here on the yard has no recipes. */
  private choose(bench: RigBench) {
    this.free = new FreeCraft({ ...bench, ray: (x, y) => this.ray(x, y), steam: at => this.steam(at) }, new URLSearchParams(location.search).get('sample') === '1');
    this.show.textContent = '困った時'; this.more.textContent = '最初に戻す';
    this.guide = new FreeGuide(this.free, this.root, p => this.onScreen(p));
    this.fresh();
  }
  /** The yard with its recipes again. */
  private unchoose() {
    if (!this.free || this.always) return;
    this.free = undefined; this.guide?.remove(); this.guide = undefined;
    this.show.textContent = 'お手本を見る';
    this.hand.style.opacity = '0';
    this.fresh();
  }
  private fresh() { this.fire = new FireCraft(this.fire.ready); this.things.clear(); this.lost(); }
  /** The button stands to the right of the game's own button for the fire, and only together with it. */
  private beside() {
    const label = this.always || this.active || !this.wanted ? undefined : Array.from(document.querySelectorAll<HTMLElement>('#actions span')).find(e => e.textContent === '火を起こす'), on = label?.closest('button');
    if (this.choice.hidden === !!on) this.choice.hidden = !on;
    if (!on) return;
    const left = parseFloat(on.style.left) + parseFloat(on.style.width) + 20 + 'px', { top, height } = on.style;
    if (this.choice.style.left !== left || this.choice.style.top !== top || this.choice.style.height !== height) Object.assign(this.choice.style, { left, top, height, fontSize: parseFloat(height) * .31 + 'px' });
  }

  // ---- the page ----
  /** A material of the game came by: its noise image also serves this yard. */
  learn(id: number, name: string, images: [string, number][]) {
    this.ids[name] = id;
    if (name !== 'camp') return;
    this.noise = images.find(([key]) => key === 'noise')?.[1] ?? 3;
    this.define(this.noise);
  }
  /** Finds the mesh of the old workshop, which lies all about the clearing and holds the earth inside it. */
  watch(slot: number, v: Float32Array) {
    if (v.length < 525 * 8 || slot < 0) return;
    // It begins with the corner of its ground, see Bank in MeatMakeView.cs.
    const [x, y, z] = CraftYard.middle;
    if (Math.abs(v[0] - x + .384) > .002 || Math.abs(v[1] - y) > .01 || Math.abs(v[2] - z + .32) > .002 || Math.abs(v[10] - v[2] - .032) > .002) return;
    this.old = slot;
  }
  /** Another deer: evening again. The bow and the board are kept. */
  again() {
    if (this.active) this.close();
    this.fire = new FireCraft(!this.free && this.fire.lit || this.fire.ready);
    this.settle(this.coming + 1);
    this.rig.reset(); this.oven.reset();
    this.inPit.state = this.leaveSoon = 0; this.tend.hidden = true;
    this.handed = this.gone = false;
    this.dusk = 1;
    this.things.clear();
    if (this.always) this.free?.reset(); else this.unchoose();
    this.lost();
  }
  /** The graphics forgot every mesh. */
  lost() { this.extra.clear(); this.levels.clear(); for (const t of this.things.values()) t.fresh = true; this.shape = { fluff: -1, twine: -1, notch: -1, heat: -1, dust: -1, burnt: -1 }; }

  /** True when this yard takes the wish to build something, because nothing burns yet. */
  takes(request: number) {
    if (request & (commands.sameForest | commands.otherForest)) this.coming = request & commands.sameForest ? this.forest : [1, 3, 0, 2][this.forest]; // as GameSession.forest
    if (this.free && request === commands.visit && !this.active) { this.open(); return true; }
    if (request !== commands.visit || this.active || this.foreign || this.fire.lit && (this.gone || this.made !== 0)) return false;
    this.open();
    return true;
  }
  /** Which of the four woods this is. The game counts from 1. */
  settle(number: number) { this.forest = this.coming = Math.max(0, Math.min(3, number - 1)); this.oven.longLeaf = this.woods.longLeaf; }
  private forest = 0;
  private coming = 0;
  get woods() { return craftWoods[this.forest]; }
  private get twigs() { return this.forest === 3 ? Stuff.Pole : Stuff.Bark; } // a birch is white only where it is thick
  private has(way: FireWay) { return this.woods.ways.includes(way); }
  private get proposal() { const w = this.woods.ways; return w[Math.floor(this.offering / 5) % w.length]; }
  private foreign = false;
  get wanted() { return !this.fire.lit && !this.foreign; }

  private open() {
    this.cancel?.();
    this.active = true;
    this.chips = [];
    this.from = this.look && { look: this.look, t: 0 };
    this.before = this.leaving = 0;
    this.quiet = .5;
    if (!this.things.size) { this.lay(); if (this.free) this.burn(); else { this.said = this.woods.hello; this.sayUntil = this.clock + 4; } }
    document.getElementById('hud')!.classList.add('crafting');
    this.root.hidden = false;
  }
  /** The free yard begins beside a fire that burns already. */
  private burn() {
    const f = this.fire;
    for (const t of this.things.values()) if (['stone', 'leaves', 'twigs', 'wood'].includes(t.name)) { this.toHearth(t); t.at = [...t.to]; } else if (t.id !== 'sheet') t.shown = false;
    f.go(FireStep.Build); f.lit = true; f.fire = 1; f.burning = 20;
    this.said = ''; this.sayUntil = 0;
  }
  private close() {
    this.active = false;
    this.pointer = this.held = this.grip = undefined;
    this.sound.rub(0, 500);
    document.getElementById('hud')!.classList.remove('crafting');
    this.root.hidden = true;
  }
  private goBack() {
    const f = this.fire;
    if (this.free) return this.free.game ? this.part() : this.handed || this.always || this.free.touched ? this.handOver(512) : (this.close(), this.unchoose());
    if (f.step === FireStep.Build) { if (this.oven.serving) { this.oven.stop(); return this.part(); } return this.oven.busy ? this.oven.stop() : this.rig.busy ? this.rig.stop() : this.handOver(0); }
    if (f.step !== FireStep.Yard && f.step < FireStep.Carry) { f.go(FireStep.Yard); this.held = this.grip = undefined; this.tidy(); } else this.close();
  }
  /** Something stands or is half built, so it can be taken apart. */
  private get rigged() { return this.rig.under !== 'none' || this.oven.begun !== 'none'; }
  /** What stands ready, in the bits of WebCommands.cs. */
  private get made() {
    const o = this.oven, r = this.rig.done;
    return r === 'pole' ? 1 : r === 'tripod' ? 2 : o.done === 'pit' ? 64 : o.done === 'hearth' ? 16 | (o.wall >= 1 ? 32 : 0) : 0;
  }
  private leaveSoon = 0;
  private leaveAt = 0;
  /** Back to the eye of the game. */
  private part() { this.leaving = .001; for (const e of [this.cook, this.back, this.show, this.more, this.hint]) e.hidden = true; }

  /** The game tells what lies in the pit: 1 a bare cut, 5 one that was laid there just now, 2 a buried one. */
  pit(state: number, half: Vec, bottom: number) {
    if (this.free) { // 8 a cut for the stand, 9 one that was brought just now; `bottom` is its weight
      if (state > 9) return this.free.shape(state, half, bottom);
      if (state < 8) this.free.bring(); else if (state === 9 || !this.free.game) this.free.bring(half, bottom);
      if (state === 9 && !this.active) this.open();
      return;
    }
    this.inPit = { state: state & 3, half, bottom };
    if (state === 5 && !this.active) this.attend();
  }
  /** The leaves, or digging it out again. */
  private attend() {
    const p = this.inPit;
    if (this.active || !p.state || this.fire.step !== FireStep.Build) return;
    if (p.state === 2) this.oven.unearth(p.half, p.bottom); else this.oven.wrap(p.half, p.bottom);
    this.open();
  }
  private offered() { // the button beside the pit
    const p = this.inPit, k = this.look, d = k && sub(add(CraftYard.middle, CraftOven.pit), k.eye), far = d ? Math.hypot(...d) : 9;
    const near = !!p.state && !this.active && !!k && far < 2.7 && dot(d!, k.way) > .80 * far;
    if (this.tend.hidden === near) this.tend.hidden = !near;
    const text = p.state === 2 ? '掘り出す' : '葉で包む';
    if (near && this.tend.textContent !== text) this.tend.textContent = text;
  }
  /** The two stones on that side make room for the pit. */
  private toRim() {
    let n = 0;
    for (const t of this.things.values()) if (t.name === 'stone' && t.placed && t.to[0] < -.05 && Math.abs(t.to[2]) < .12) { t.to = [CraftOven.pit[0], 0, Math.sign(t.to[2]) * .195]; n++; }
    if (n) this.sound.knock(1500, .06, .5);
  }
  private emptyPit() {
    if (this.oven.begun === 'pit') for (const t of this.things.values()) if (t.name === 'stone' && t.placed && Math.abs(t.to[0] - CraftOven.pit[0]) < .02) t.to = [-.13, 0, Math.sign(t.to[2]) * .075];
    this.oven.reset();
  }
  private crumb(at: Vec, way: Vec, glowing = false) {
    const r = Math.random, far = Math.hypot(way[0], way[2]), by = far > .01 ? .55 / Math.max(.25, far) : 0;
    if (this.chips.length > 40) this.chips.shift();
    this.chips.push({ at: add(at, [.05 * (r() - .5), .01, .05 * (r() - .5)]), way: [way[0] * by + .12 * (r() - .5), way[1] < 0 ? -.1 : .5 + .25 * r(), way[2] * by + .12 * (r() - .5)], yaw: 6 * r(), age: 0, kind: glowing ? 4 : 3 });
  }
  private steam(at: Vec) {
    const r = Math.random;
    if (this.puffs.length < 64) this.puffs.push({ at, way: [.06 * (r() - .5), .20 + .10 * r(), .05 * (r() - .5)], age: 0, life: 1.1 + .6 * r(), size: .030, thick: .9, seed: r() });
  }
  /** Gives the fire and what stands over it to the game. `way`: 4 on to its own yard, 8 the deer to the pole. See WebCommands.cs. */
  private handOver(way: number) {
    const made = this.made;
    if (!this.fire.lit || this.leaving || !this.send?.(1 << 21 | way | (way & 384 ? 0 : made))) return;
    this.handed = true;
    if (way === 4 || made && way < 512) this.gone = true;
    this.leaving = .001;
    // The game sends its buttons again only when they change.
    document.querySelectorAll('#actions span').forEach(label => { if (label.textContent === '火を起こす') label.textContent = '調理場を作る'; });
    for (const e of [this.cook, this.back, this.show, this.more, this.hint]) e.hidden = true;
  }

  // ---- what lies about ----
  private lay() {
    this.taken.clear();
    const put = (id: string, name: string, upload: MeshUpload, x: number, z: number, near: number, { y = 0, yaw = 0, roll = 0, lean = 0 } = {}) => {
      const home: Vec = [x, y, z];
      this.things.set(id, { id, name, slot: CraftYard.first - this.things.size, upload, home, at: [...home], to: [...home], yaw, toYaw: yaw, roll, lean, size: [1, 1, 1], near, shown: true, placed: false, fresh: true });
    };
    const w = this.woods, lie = (id: string): [number, number] => w.at[id] ?? [0, 0];
    for (let n = 0; n < 6; n++) put('stone' + n, 'stone', craftParts.stone(n, w.worn, w.smallStones), ...lie('stone' + n), .07, { yaw: n * 1.3 });
    put('leaves', 'leaves', woodParts.litter(this.forest), ...lie('leaves'), .10);
    put('twigs0', 'twigs', craftParts.twigs(21, false, this.twigs), ...lie('twigs0'), .08, { yaw: .12 });
    put('twigs1', 'twigs', craftParts.twigs(34, false, this.twigs), ...lie('twigs1'), .08, { yaw: -.10 });
    for (let n = 0; n < 3; n++) put('wood' + n, 'wood', craftParts.wood(n + 3), ...lie('wood' + n), .07, { yaw: [.08, -.06, .12][n] });
    put('sheet', 'sheet', craftParts.sheet(), +.08, .50, 0);
    put('nest', 'bark', this.nest.upload, -.21, .50, .09, { y: .010 });
    put('twine', 'fibre', this.twine.upload, -.12, .395, .10, { yaw: .04 });
    put('halfA', 'billet', craftParts.half(1), ...lie('halfA'), .07);
    put('halfB', 'billet', craftParts.half(2), ...lie('halfA'), .07, { yaw: Math.PI });
    put('board', 'board', craftParts.board(0, false), 0, .30, .10);
    put('knife', 'knife', craftParts.knife(), .15, .47, .08, { y: .016, yaw: .08, roll: 1.45 });
    put('spindle', 'spindle', craftParts.spindle(), .00, .54, .06, { y: .021, lean: -Math.PI / 2 });
    put('press', 'press', craftParts.press(), .25, .525, .05, { y: .008 });
    put('bow', 'bow', craftParts.bow(), .37, .405, .12, { y: .010, yaw: .10 });
    put('stalk', 'stalk', wayParts.stalk(), ...lie('stalk'), .07, { y: .007, yaw: -.06, lean: -Math.PI / 2 });
    put('pad', 'pad', wayParts.pad(() => 0), ...lie('pad'), .045);
    put('pyrite', 'pyrite', wayParts.pyrite(), ...lie('pyrite'), .045, { y: .019 });
    put('flint', 'flint', wayParts.flint(), ...lie('flint'), .045, { y: .012, yaw: .7, roll: Math.PI / 2 });
    put('lens', 'lens', wayParts.rim(), ...lie('lens'), .06, { y: .006, yaw: .5 });
    for (const way of Object.keys(wayThings) as FireWay[]) if (!this.has(way)) for (const id of wayThings[way]) this.thing(id).shown = false;
    this.thing('board').shown = false;
    const f = this.fire;
    if (f.strung) this.thing('twine').shown = false;
    if (f.split >= 1) { this.thing('halfA').shown = this.thing('halfB').shown = false; this.thing('board').shown = true; }
    this.tidy();
  }
  private thing(id: string) { return this.things.get(id)!; }

  /** Where everything rests when nobody works on it. */
  private tidy() {
    const f = this.fire, w = CraftYard.work;
    const rest = (id: string, at: Vec, yaw: number, roll = 0, lean = 0) => { const t = this.thing(id); t.to = at; t.toYaw = yaw; t.roll = roll; t.lean = lean; };
    if (f.step < FireStep.Carry) rest('nest', f.fluff >= 1 ? [.19, .002, .34] : f.fluff > 0 ? [-.21, .010, .50] : this.thing('nest').home, 0);
    rest('twine', f.twine >= 1 ? [-.12, .002, .395] : this.thing('twine').home, .04);
    if (f.split < 1) for (const id of ['halfA', 'halfB']) rest(id, this.thing(id).home, id === 'halfA' ? 0 : Math.PI);
    rest('knife', this.thing('knife').home, .08, 1.45);
    rest('spindle', this.thing('spindle').home, 0, 0, -Math.PI / 2);
    rest('press', this.thing('press').home, 0);
    rest('bow', f.strung ? [0, .010, .385] : this.thing('bow').home, f.strung ? .04 : .10);
    if (f.split >= 1) rest('board', [w[0], 0, w[2]], 0);
    rest('stalk', this.thing('stalk').home, -.06, 0, -Math.PI / 2);
    for (const id of ['pad', 'pyrite', 'lens']) rest(id, this.thing(id).home, id === 'lens' ? .5 : 0);
    rest('flint', this.thing('flint').home, .7, Math.PI / 2);
  }
  /** The free place is cleared for the pad. */
  private clearBoard() { if (this.fire.split >= 1) { const t = this.thing('board'); t.to = [-.14, 0, .165]; t.toYaw = .12; } }

  private static slotAt(n: number): Vec { const a = TAU * (n + .5) / 6; return [.15 * Math.cos(a), 0, .15 * Math.sin(a)]; }
  private taken = new Set<number>();

  private toHearth(t: Thing) {
    const f = this.fire;
    if (t.placed) return;
    if (t.name === 'stone') {
      let best = -1, far = 9;
      for (let n = 0; n < 6; n++) { const s = CraftYard.slotAt(n), d = Math.hypot(s[0] - t.at[0], s[2] - t.at[2]); if (!this.taken.has(n) && d < far) { far = d; best = n; } }
      this.taken.add(best);
      t.to = CraftYard.slotAt(best);
      f.stones++;
      this.sound.knock(1700, .05, .5);
      if (f.stones === 6) this.learnt('stone');
    } else if (t.name === 'leaves') { t.to = [0, .002, 0]; f.leaves = true; this.sound.knock(3800, .22, .16); this.learnt('leaves'); }
    else if (t.name === 'twigs') {
      t.to = [0, f.leaves ? .010 : 0, 0]; t.toYaw = f.twigs * .5; f.twigs++;
      t.upload = craftParts.twigs(20 + f.twigs, true, this.twigs); t.fresh = true;
      this.sound.knock(2600, .14, .3);
      if (f.twigs === 2) this.learnt('twigs');
    } else if (t.name === 'wood') {
      const a = [.5, 2.6, 4.4][f.wood];
      t.to = [Math.cos(a) * .072, .042, Math.sin(a) * .072]; t.toYaw = -a; t.lean = -.62; f.wood++;
      this.sound.knock(700, .10, .5);
      this.learnt('wood');
    } else return;
    t.placed = true;
  }

  private begin(t: Thing) { // takes a thing to the free place in front
    const f = this.fire, w = CraftYard.work;
    const to = (id: string, at: Vec, yaw = 0, roll = 0, lean = 0) => { const o = this.thing(id); o.to = at; o.toYaw = yaw; o.roll = roll; o.lean = lean; };
    if (t.name === 'bark' && f.fluff < 1) { f.go(FireStep.Fluff); to('nest', [w[0], .004, w[2]]); }
    else if (t.name === 'fibre' && f.twine < 1) { f.way = 'bow'; f.go(FireStep.Twine); to('twine', [w[0], .006, w[2]]); }
    else if ((t.name === 'fibre' || t.name === 'bow') && !f.strung) {
      if (f.twine < 1) return this.speak('先に、繊維をよって縄を作ろう');
      f.strung = true; this.thing('twine').shown = false; to('bow', [0, .010, .385], .04); this.sound.knock(420, .18, .5); this.learnt('cord');
    } else if ((t.name === 'billet' || t.name === 'knife' || t.name === 'board') && f.split < 1) {
      if (!f.way || !this.drills(f.way)) f.way = this.has('hand') ? 'hand' : 'bow';
      f.go(FireStep.Split); this.cleft = f.split; to('halfA', [w[0], 0, w[2]]); to('halfB', [w[0], 0, w[2]], Math.PI);
    } else if ((t.name === 'board' || t.name === 'knife') && f.notch < 1) { f.go(FireStep.Notch); to('board', [w[0], 0, w[2]]); }
    else if (['stalk', 'flint', 'pyrite', 'pad', 'lens'].includes(t.name)) {
      const nest = (): void => to('nest', [w[0] + .165, .002, w[2] + .045]);
      if (f.fluff < 1) return this.speak('先に、樹皮をほぐして火口を作ろう');
      if (t.name === 'stalk') {
        f.way = 'hand';
        if (f.split < 1 || f.notch < 1) return this.speak(f.split < 1 ? '先に、丸太を割って板を作ろう' : '先に、板に切り欠きを削ろう');
        return this.startPalm();
      }
      this.clearBoard(); nest();
      to('pad', [w[0], 0, w[2]]);
      if (t.name === 'lens' || t.name === 'pad' && (f.way === 'lens' || !this.has('stone'))) { f.work(FireStep.Lens); this.sound.knock(2400, .04, .3); }
      else { f.work(FireStep.Strike); to('pyrite', add(w, SparkBed.strikeAt)); this.sound.knock(1500, .06, .4); }
    }
    else if (['board', 'spindle', 'bow', 'press', 'knife'].includes(t.name) || t.id === 'nest' && f.fluff >= 1) {
      if ((f.way === 'hand' || !this.has('bow')) && f.split >= 1 && f.notch >= 1 && ['board', 'knife', 'nest'].includes(t.id)) return this.startPalm();
      if (!f.ready) return this.speak({ bark: '先に、樹皮をほぐして火口を作ろう', fibre: '先に、繊維をよって縄を作ろう', cord: '先に、縄を枝に張ろう', billet: '先に、丸太を割って板を作ろう', board: '先に、板に切り欠きを削ろう', '': '' }[f.missing]);
      f.work(FireStep.Drill);
      to('press', [w[0], .016 + .155 - .006, w[2]]);
      to('spindle', [w[0], .013, w[2]]);
      to('nest', [w[0] + .165, .002, w[2] + .045]);
      this.sound.knock(900, .06, .4);
    } else if (['stone', 'leaves', 'twigs', 'wood'].includes(t.name)) this.toHearth(t);
  }

  private drills(way: FireWay) { return (way === 'bow' || way === 'hand') && this.has(way); }
  private startPalm() {
    const w = CraftYard.work, stalk = this.thing('stalk'), nest = this.thing('nest');
    this.fire.work(FireStep.Palm);
    stalk.to = [w[0], .013, w[2]]; stalk.toYaw = 0; stalk.lean = 0;
    nest.to = [w[0] + .165, .002, w[2] + .045];
    this.sound.knock(900, .06, .4);
  }

  private learnt(what: string) {
    this.asked = false;
    if (this.taught.has(what)) return;
    this.taught.add(what);
    try { localStorage.setItem('wild-craft', JSON.stringify([...this.taught])); } catch { /* shown again next time */ }
  }
  private speak(text: string) { this.said = text; this.sayUntil = this.clock + 2.6; }

  // ---- the hand ----
  private attach() {
    const c = this.canvas, place = (e: PointerEvent): [number, number] => { const r = c.getBoundingClientRect(); return [(e.clientX - r.left) / r.width, (e.clientY - r.top) / r.height]; };
    const on = (kind: 'pointerdown' | 'pointermove' | 'pointerup' | 'pointercancel', act: (e: PointerEvent) => void) =>
      c.addEventListener(kind, e => { if (this.active) { e.preventDefault(); act(e); } });
    on('pointerdown', e => {
      if (this.pointer || e.button || this.looking) return;
      try { c.setPointerCapture(e.pointerId); } catch { /* already lifted */ }
      const [x, y] = place(e);
      this.pointer = { id: e.pointerId, x, y, downX: x, downY: y, moved: 0, last: this.ground(x, y), fall: 0 };
      this.down(x, y, e.pointerType === 'touch');
    });
    on('pointermove', e => { if (this.pointer?.id === e.pointerId) this.move(...place(e)); else if (!this.pointer && e.pointerType === 'mouse') this.free?.hover(...place(e)); });
    on('pointerup', e => { if (this.pointer?.id === e.pointerId) this.up(false); });
    on('pointercancel', e => { if (this.pointer?.id === e.pointerId) this.up(true); });
    window.addEventListener('blur', () => { if (this.active && this.pointer) this.up(true); });
  }

  /** Where the finger points on a level plane, in metres from the middle of the yard. */
  private ray(x: number, y: number) {
    const k = this.look!;
    return { from: sub(k.eye, CraftYard.middle), way: add(k.way, sub(times(k.right, (2 * x - 1) / CraftYard.lensX), times(k.up, (2 * y - 1) / CraftYard.lensY))) };
  }
  /** Two fingers move the eye, and the wheel brings it nearer. While something is in the hand a second finger or the wheel turns it instead. */
  private looking = false; // two fingers move the eye, until both are gone
  private twoFingers() {
    const c = this.canvas, on = new Map<number, [number, number]>(), far = () => { const [a, b] = [...on.values()]; return Math.hypot(a[0] - b[0], a[1] - b[1]); };
    let last = 0, turner = -1;
    c.addEventListener('wheel', e => {
      if (!this.active || !this.free) return;
      e.preventDefault();
      const cut = (d: number) => Math.max(-60, Math.min(60, d)), side = cut(e.shiftKey && !e.deltaX ? e.deltaY : e.deltaX), up = e.shiftKey ? 0 : cut(e.deltaY);
      if (this.free.turns) this.free.turn(side * .004, -up * .004); else this.free.zoom(Math.exp(up * .0022));
    }, { passive: false });
    c.addEventListener('pointerdown', e => {
      if (!this.active || !this.free) return;
      on.set(e.pointerId, [e.clientX, e.clientY]);
      if (on.size !== 2) return;
      const use = this.pointer ? this.free.second() : 'look';
      last = far(); turner = use === 'turn' ? e.pointerId : -1;
      if (use !== 'look') return;
      if (this.pointer) this.up(true);
      this.looking = true;
    });
    c.addEventListener('pointermove', e => {
      const was = on.get(e.pointerId);
      if (!was) return;
      on.set(e.pointerId, [e.clientX, e.clientY]);
      if (on.size !== 2 || !this.free) return;
      const r = c.getBoundingClientRect(), dx = e.clientX - was[0], dy = e.clientY - was[1], k = 1920 / r.width;
      if (e.pointerId === turner) this.free.turn(dx * k * FreeGuide.turning, -dy * k * FreeGuide.turning);
      else if (this.looking) { const d = far(); this.free.zoom(last / Math.max(1, d)); last = d; this.free.gaze(dx / 2 / r.width, dy / 2 / r.height); }
    });
    for (const end of ['pointerup', 'pointercancel'] as const) window.addEventListener(end, e => { on.delete(e.pointerId); if (e.pointerId === turner) turner = -1; if (!on.size) this.looking = false; });
  }
  private ground(x: number, y: number, high = 0): Vec {
    const k = this.look, m = CraftYard.middle;
    if (!k) return [0, 0, 0];
    const ray = add(k.way, sub(times(k.right, (2 * x - 1) / CraftYard.lensX), times(k.up, (2 * y - 1) / CraftYard.lensY)));
    const t = (m[1] + high - k.eye[1]) / Math.min(-.05, ray[1]), p = add(k.eye, times(ray, Math.min(6, t)));
    return [p[0] - m[0], high, p[2] - m[2]];
  }
  private onScreen(p: Vec): [number, number] {
    const k = this.look!, d = sub(add(p, CraftYard.middle), k.eye), w = Math.max(.02, dot(d, k.way));
    return [.5 + .5 * CraftYard.lensX * dot(d, k.right) / w, .5 - .5 * CraftYard.lensY * dot(d, k.up) / w];
  }

  private pick(x: number, y: number): Thing | undefined {
    let best: Thing | undefined, least = 1;
    for (const t of this.things.values()) {
      if (!t.shown || !t.near || t.placed || !this.mayTake(t)) continue;
      const high = t.name === 'billet' ? .10 : .02;
      for (const along of t.name === 'stalk' ? [0, .1, .2, .3, .4] : [0]) { // a long thing may be taken anywhere
        const [a, b] = this.onScreen([t.at[0] + along, t.at[1] + high, t.at[2]]), [c] = this.onScreen([t.at[0] + along + t.near, t.at[1] + high, t.at[2]]);
        const reach = Math.max(.030, Math.abs(c - a)) * (t.name === 'billet' ? 1.3 : 1), d = Math.hypot(x - a, (y - b) * 9 / 16) / reach;
        if (d < least) { least = d; best = t; }
      }
    }
    return best;
  }
  private mayTake(t: Thing) {
    const f = this.fire;
    if (f.step === FireStep.Yard) return true;
    if (f.step === FireStep.Lay) return t.id === 'nest' || ['leaves', 'twigs', 'wood', 'stone'].includes(t.name);
    return f.step === FireStep.Grow && ['twigs', 'wood', 'stone'].includes(t.name);
  }

  private down(x: number, y: number, fingers = false) {
    const f = this.fire, w = CraftYard.work;
    this.quiet = 0;
    if (this.free) return this.free.down(x, y, fingers);
    if (f.step === FireStep.Build) {
      // What was begun comes first where things lie close together.
      this.usesOven = !this.rig.busy && !(this.rig.under !== 'none' && this.rig.reaches(x, y)) && this.oven.down(x, y);
      return this.usesOven ? undefined : this.rig.down(x, y);
    }
    if (f.step === FireStep.Yard || f.step === FireStep.Lay || f.step === FireStep.Grow) {
      const t = this.pick(x, y);
      if (t) this.held = { thing: t, off: sub(t.at, this.ground(x, y)) };
    } else if (f.step === FireStep.Drill) this.grip = this.ground(x, y, .10)[0] - w[0] - f.drill.bow;
    else if (f.step === FireStep.Strike) this.blow = { y, x, at: performance.now(), done: false };
    else if (f.step === FireStep.Lens) { f.sun.held = true; this.lensFrom = { x: f.sun.x, high: f.sun.high, px: this.ground(x, y)[0], py: y }; }
    else if (f.step === FireStep.Carry) { const g = this.ground(x, y); if (Math.hypot(g[0] - w[0], g[2] - w[2] - .02) < .12) this.carried = .001; }
  }

  private move(x: number, y: number) {
    const p = this.pointer!, f = this.fire, w = CraftYard.work, at = this.ground(x, y);
    p.moved += Math.hypot(x - p.x, (y - p.y) * 9 / 16);
    this.quiet = 0;
    if (this.free) { this.free.move(x, y); Object.assign(p, { x, y, last: at }); return; }
    if (f.step === FireStep.Build) { (this.usesOven ? this.oven : this.rig).move(x, y); Object.assign(p, { x, y, last: at }); return; }
    const far = Math.hypot(at[0] - p.last[0], at[2] - p.last[2]), inside = Math.hypot(at[0] - w[0], at[2] - w[2]);
    if (this.held && p.moved > .006) {
      const t = this.held.thing, to = add(at, this.held.off);
      t.to = [Math.max(-.75, Math.min(.75, to[0])), .055, Math.max(-.40, Math.min(.62, to[2]))];
    } else if (f.step === FireStep.Fluff) {
      if (inside < .15) { this.rubbed(far * 1.0, 1900); if (f.rub(far)) this.finished('bark'); }
    } else if (f.step === FireStep.Twine) {
      const right = Math.max(0, at[0] - p.last[0]);
      if (right) { this.rubbed(right * 1.3, 2600); if (f.rub(right)) this.finished('fibre'); }
    } else if (f.step === FireStep.Split) {
      p.fall = y > p.y ? p.fall + y - p.y : 0;
      if (p.fall > .10) {
        p.fall = -9; // one blow per stroke
        this.sound.knock(520, .12, .9);
        if (f.strike()) this.finished('billet');
      }
    } else if (f.step === FireStep.Palm) {
      const up = p.y - y, side = Math.abs(x - p.x) * 16 / 9;
      if (up > 1.1 * side) { if (f.drill.high < 1 && f.drill.high + up / .20 >= 1) this.sound.knock(700, .05, .25); f.drill.high = Math.min(1, f.drill.high + up / .20); }
      else this.rolled += at[0] - p.last[0];
    } else if (f.step === FireStep.Strike) {
      const b = this.blow, now = performance.now();
      if (y <= p.y) { Object.assign(b, { y, x, at: now }); if (b.done && y < .5) b.done = false; }
      else if (!b.done && y - b.y > .10) {
        b.done = true; // one shower per stroke
        const many = f.pad.strike((y - b.y) / Math.max(.02, (now - b.at) / 1000), (x - b.x) * 16 / 9 / (y - b.y));
        this.sound.knock(3600, .05, .25 + .05 * many); this.sound.knock(1500, .07, .5);
      }
    } else if (f.step === FireStep.Lens) {
      const s = f.sun, k = this.lensFrom;
      s.high = Math.max(.035, Math.min(.21, k.high - (y - k.py) * .34));
      s.x = Math.max(-.055, Math.min(.055, k.x + (this.ground(x, k.py)[0] - k.px) * .6));
    } else if (f.step === FireStep.Notch) {
      if (Math.hypot(at[0] - w[0], at[2] - w[2] - .016) < .05) {
        this.knife = at;
        this.rubbed(far * 2, 3000);
        this.strokes += far;
        if (this.strokes > .045) { this.strokes = 0; this.chip(); }
        if (f.rub(far)) this.finished('board');
      }
    }
    Object.assign(p, { x, y, last: at });
  }

  private up(cancelled: boolean) {
    const p = this.pointer!, f = this.fire, held = this.held;
    this.pointer = this.held = this.grip = undefined;
    f.sun.held = false;
    if (this.free) return this.free.up(cancelled);
    if (f.step === FireStep.Build) return (this.usesOven ? this.oven : this.rig).up(cancelled);
    if (!held) return;
    const t = held.thing, d = Math.hypot(t.to[0], t.to[2]), w = CraftYard.work, tap = p.moved < .012;
    t.to = [t.to[0], Math.max(0, t.home[1] > .008 ? t.home[1] - .008 : t.home[1]), t.to[2]];
    if (cancelled) { if (!tap) t.to = t.home; return; }
    if (f.step === FireStep.Lay && t.id === 'nest') {
      if (!tap && d > .22) return void (t.to = [CraftYard.work[0] + .05, .03, CraftYard.work[2]]);
      if (!f.bed) { t.to = [w[0] + .05, .002, w[2]]; return this.speak('先に、' + this.woods.litter + 'と小枝を石の中へ積もう'); }
      t.to = [0, .012, .045];
      t.placed = true;
      f.go(FireStep.Grow);
      this.learnt('lay');
      return;
    }
    const fuel = ['stone', 'leaves', 'twigs', 'wood'].includes(t.name);
    if (tap) return f.step === FireStep.Yard ? this.begin(t) : this.toHearth(t);
    if (fuel && d < .25) this.toHearth(t);
    else if (!fuel && f.step === FireStep.Yard) {
      if (Math.hypot(t.to[0] - w[0], t.to[2] - w[2]) < .17 || Math.hypot(p.last[0] - w[0], p.last[2] - w[2]) < .12 || t.name === 'fibre' && f.twine >= 1 && Math.hypot(t.to[0] - this.thing('bow').at[0], t.to[2] - this.thing('bow').at[2]) < .22) this.begin(t);
      if (f.step === FireStep.Yard && !['twine', 'bow'].includes(t.id)) this.tidy();
    }
  }

  private finished(what: string) {
    this.learnt(what);
    this.fire.go(FireStep.Yard);
    this.sound.rub(0, 500);
    if (what === 'billet') {
      this.thing('board').shown = true;
      this.thing('board').at = [...this.thing('halfA').at];
      this.thing('halfA').shown = false;
      const b = this.thing('halfB'); // the other half stays as firewood
      b.to = [b.home[0] - .04, .002, b.home[2] - .02]; b.near = 0;
    }
    this.tidy();
    if (what === 'bark') this.speak('鳥の巣の形の火口ができた'); else if (what === 'fibre') this.speak('丈夫な縄ができた'); else if (what === 'billet') this.speak('まっすぐ割れた。この板を使う'); else if (what === 'board') this.speak('切り欠きができた。ここに黒い粉がたまる');
  }
  private loud = 0; private bright = 800;
  private rubbed(amount: number, tone: number) { this.loud = Math.min(.22, this.loud + amount * 1.6); this.bright = tone; }
  private chip(from?: Vec) {
    const r = Math.random;
    if (this.chips.length > 26) this.chips.shift();
    const w = CraftYard.work;
    this.chips.push({ at: from ? add(from, [.02 * (r() - .5), 0, 0]) : [w[0] + .008 * (r() - .5), .018, w[2] + .016], way: [.14 * (r() - .5), .10 + .12 * r(), .08 + .10 * r()], yaw: 6 * r(), age: 0, kind: Math.floor(3 * r()) });
  }

  // ---- time ----
  private caption(): string {
    const f = this.fire, d = f.drill;
    if (this.free) return this.free.caption;
    if (this.clock < this.sayUntil) return this.said;
    switch (f.step) {
      case FireStep.Yard: return {
        stone: f.stones ? '石で丸く囲う' : '石を運んで、丸く囲う', leaves: this.woods.litter + 'を石の中へ', twigs: '小枝を' + this.woods.litter + 'に立てかける',
        bark: '手前の樹皮を取って、火口を作る', fibre: '細い繊維を取って、縄を作る', cord: '縄を曲がった枝に張って、弓にする',
        billet: '短い丸太を取って、割る', board: '板を取って、切り欠きを削る', drill: '弓を板の上へ。火起こしを始める',
        stalk: '細長い茎を、板の上へ', flint: '黒い石を手前へ。打って火花を出す', lens: 'レンズを手前へ。夕日を集める',
        '': wayOffers[this.proposal].say,
      }[f.next]!;
      case FireStep.Fluff: return 'こすってほぐす。細いほど火がつきやすい';
      case FireStep.Twine: return '右へ何度もなでて、2 本をより合わせる';
      case FireStep.Split: return '上から下へ、強く打つ';
      case FireStep.Notch: return '光る所をこすって、切り欠きを削る';
      case FireStep.Palm:
        if (d.ember > 0) return '粉が自分で赤くなった。そのまま';
        if (d.high < .04) return '手が下まで来た。上へ引いて、持ち直す';
        if (d.tip > 300) return 'その調子。焦げた粉がたまっている';
        if (d.tip > 170) return '煙が出てきた。休まずもむ';
        return d.lost && d.tip < 60 ? '火種が消えた。もう一度もむ' : '左右に細かく動かして、両手で茎をもむ';
      case FireStep.Strike:
        if (f.pad.caught >= 1) return '火花が残った。赤い点が広がる';
        if (f.pad.missed > 2) return '火花がそれた。速く、まっすぐ下へ';
        return f.pad.caught > 0 ? '火花が乗った。続けて打つ' : '上から下へ、すばやくこすり落とす';
      case FireStep.Lens: {
        const s = f.sun;
        if (d.ember > 0) return '赤くなった。そのまま動かさない';
        if (!s.held) return d.lost ? '火種が消えた。もう一度、光を集める' : 'レンズを押さえて、上下に動かす';
        if (Math.abs(s.x) > SparkBed.wide) return '光を、茶色いきのこの上へ';
        return s.strong > .75 ? '一番小さい。そのまま止める' : s.high < SunLens.focus ? 'もう少し上へ。光の点を小さく' : '少し下へ。光の点を小さく';
      }
      case FireStep.Drill:
        if (d.ember > 0) return '粉が自分で赤くなった。そのまま';
        if (d.tip > 300) return 'その調子。焦げた粉がたまっている';
        if (d.tip > 170) return '煙が出てきた。もっと速く';
        return d.lost ? '火種が消えた。もう一度、左右に大きく' : '弓をつかんで、左右に大きく動かす';
      case FireStep.Carry: return '火種ができた。つまんで、火口へ移す';
      case FireStep.Blow: return d.spent || d.air < .05 ? '指を離して、息を吸う' : '押している間、息を吹く';
      case FireStep.Lay: return f.bed ? '燃えている。積んだ' + this.woods.litter + 'の下へ' : '先に、' + this.woods.litter + 'と小枝を石の中へ積む';
      case FireStep.Grow: return f.wood < 3 ? '火が育つ。薪を足す' : '焚き火ができた';
      case FireStep.Build:
        if (this.oven.busy || this.oven.begun !== 'none') return this.oven.caption();
        return this.rigged || this.rig.busy ? this.rig.caption() : ['二股の棒 2 本と長い棒で、鹿を丸ごと焼く竿', '細い棒 3 本と蔓で、肉を吊るす三脚', '平たい石で、石のかまど', '掘り棒と葉で、穴の蒸し焼き'][this.offer];
    }
  }

  /** The course of the hand that shows how: metres in the yard, and whether it presses. */
  private lesson(): { what: string; path: (t: number) => [Vec, boolean] } | undefined {
    const f = this.fire, w = CraftYard.work, drag = (a: Vec, b: Vec) => (t: number): [Vec, boolean] => {
      const u = ease((t - .15) / .6);
      return [add(blend(a, b, u), [0, .05 * Math.sin(Math.PI * u), 0]), t > .1 && t < .82];
    };
    const at = (id: string) => this.thing(id).at;
    switch (f.step) {
      case FireStep.Build: return this.oven.busy || this.oven.begun !== 'none' || !this.rigged && !this.rig.busy && this.offer > 1 ? this.oven.lesson() : this.rig.lesson();
      case FireStep.Yard: {
        const next = f.next || wayOffers[this.proposal].first, free = [...this.things.values()].find(t => t.name === (next === 'cord' ? 'fibre' : next === 'drill' ? 'bow' : next) && !t.placed && t.shown);
        if (!free) return;
        const slot = [0, 1, 2, 3, 4, 5].find(n => !this.taken.has(n)) ?? 0;
        const to: Vec = next === 'stone' ? CraftYard.slotAt(slot) : next === 'leaves' || next === 'twigs' ? [0, 0, 0] : next === 'cord' ? at('bow') : w;
        return { what: next === 'bark' || next === 'fibre' || next === 'billet' || next === 'board' || next === 'flint' || next === 'lens' || next === 'stalk' ? next + '-take' : next, path: drag(free.at, to) };
      }
      case FireStep.Fluff: return { what: 'bark', path: t => [[w[0] + .055 * Math.cos(t * TAU * 2), .02, w[2] + .035 * Math.sin(t * TAU * 2)], true] };
      case FireStep.Twine: return { what: 'fibre', path: t => { const u = t * 2 % 1; return [[w[0] - .16 + .32 * ease(u / .75), .01, w[2]], u < .78]; } };
      case FireStep.Split: return { what: 'billet', path: t => { const u = t * 2 % 1; return [[w[0], .33 - .22 * ease((u - .2) / .35), w[2]], u > .15 && u < .7]; } };
      case FireStep.Notch: return { what: 'board', path: t => [[w[0] + .003 * Math.sin(t * 40), .016, w[2] + .016 + .016 * Math.sin(t * TAU * 4)], true] };
      case FireStep.Palm: return { what: 'palm', path: t => t < .8 ? [[w[0] + .045 * Math.sin(t * TAU * 6), .30 - .26 * t / .8, w[2]], true] : [[w[0], .04 + .26 * ease((t - .8) / .16), w[2]], true] };
      case FireStep.Strike: return { what: 'strike', path: t => { const u = t * 2 % 1; return [[w[0] + .03, .17 - .14 * ease((u - .25) / .25), w[2]], u > .15 && u < .7]; } };
      case FireStep.Lens: return { what: 'focus', path: t => [[w[0] + .05, .05 + .09 * ease((t - .15) / .5), w[2]], t > .1 && t < .95] };
      case FireStep.Drill: return { what: 'drill-turn', path: t => [[w[0] + .13 * Math.sin(t * TAU * 1.5), .10, w[2] + .06], true] };
      case FireStep.Carry: return { what: 'carry', path: drag([w[0], .01, w[2] + .025], at('nest')) };
      case FireStep.Blow: return { what: 'blow', path: t => [add(at('nest'), [0, .01, .02]), t > .15 && t < .85] };
      case FireStep.Lay: return f.bed ? { what: 'lay', path: drag(at('nest'), [0, .02, .05]) } : undefined;
      case FireStep.Grow: { const wood = [...this.things.values()].find(t => t.name === 'wood' && !t.placed); return wood && { what: 'wood', path: drag(wood.at, [0, .03, 0]) }; }
    }
  }

  private advance(dt: number) {
    const f = this.fire, w = CraftYard.work, d = f.drill, was = f.step, last = d.speed;
    this.clock += dt;
    this.quiet = this.pointer ? 0 : this.quiet + dt;
    const p = this.pointer, bow = this.grip !== undefined && p ? (this.ground(p.x, p.y, .10)[0] - w[0] - this.grip) / BowDrill.reach : undefined;
    const rub = this.rolled; this.rolled = 0;
    f.advance(dt, bow, !!p && f.step === FireStep.Blow, rub);
    if (f.step === FireStep.Yard && !f.next && !this.pointer) this.offering += dt;
    if (f.step === FireStep.Lens && f.sun.heat > 200) { this.loud = Math.max(this.loud, .02); this.bright = 4200; }
    if (f.step === FireStep.Drill || f.step === FireStep.Palm) {
      this.rubbed(Math.abs(d.speed) * dt * 1.4, 500 + 500 * Math.abs(d.speed));
      if (last * d.speed < 0) this.sound.knock(300, .05, .14);
    } else if (f.step === FireStep.Blow) { this.loud = Math.max(this.loud, .10 * d.breath); this.bright = 900; }
    else if (f.step >= FireStep.Lay) { if (Math.random() < dt * 9 * Math.max(f.fire, .2 * f.flame)) this.sound.knock(1500 + 2500 * Math.random(), .03, .12 + .25 * Math.random()); if (this.loud < .035 * f.fire) { this.loud = .035 * f.fire; this.bright = 420; } }
    if (was !== f.step) {
      if (f.step === FireStep.Carry) { this.carried = 0; this.grip = undefined; if (f.padded) { this.learnt(f.way === 'lens' ? 'focus' : 'strike'); this.learnt(f.way === 'lens' ? 'lens-take' : 'flint-take'); } else if (f.way === 'hand') { this.learnt('palm'); this.learnt('stalk-take'); } else { this.learnt('drill'); this.learnt('drill-turn'); } }
      if (f.step === FireStep.Build) { this.offering = 0; this.pointer = this.held = undefined; this.chips = []; for (const t of this.things.values()) if (!t.placed && t.id !== 'sheet') t.to = [t.at[0] * .5, 0, 1.9]; this.speak('焚き火ができた。次は、肉をかける台'); }
      if (f.step === FireStep.Lay) { this.learnt('blow'); this.sound.knock(260, .5, .6); }
      if (was === FireStep.Blow && f.step === f.source) this.thing('nest').to = [w[0] + .165, .002, w[2] + .045];
    }
    if (f.step === FireStep.Carry && this.carried > 0) {
      this.carried += dt / 1.1;
      if (this.carried >= 1) { this.learnt('carry'); f.go(FireStep.Blow); this.thing('nest').to = [w[0] + .03, .10, w[2]]; this.pointer = undefined; }
    }
    if (f.step === FireStep.Build) {
      if (this.free) { this.free.advance(dt); this.tellHook(); }
      // While nothing is begun, the four ways to cook are named in turn.
      if (!this.pointer) this.offering += dt;
      const free = !this.rigged && !this.rig.busy && !this.oven.busy;
      this.rig.offer = free ? this.offer : -1; this.oven.offer = free ? this.offer : -1;
      if (!this.free) { this.rig.advance(dt); this.oven.advance(dt); }
      if (this.leaveSoon && this.clock > this.leaveAt) { const way = this.leaveSoon; this.leaveSoon = 0; this.handOver(way); }
      for (const t of this.things.values()) if (t.name === 'wood' && t.placed) { const low = this.oven.roof; t.lean += ((low ? -.10 : -.62) - t.lean) * (1 - Math.exp(-dt * 6)); t.to[1] = low ? .014 : .042; }
    }
    this.sound.rub(this.loud, this.bright);
    this.loud *= Math.exp(-dt / .07);
    this.cleft += (f.split - this.cleft) * (1 - Math.exp(-dt / .05));
    for (const t of this.things.values()) {
      const quick = 1 - Math.exp(-dt * (this.held?.thing === t ? 30 : 11)), lift = this.held?.thing === t ? 0 : .10 * Math.min(.5, Math.hypot(t.to[0] - t.at[0], t.to[2] - t.at[2]));
      t.at = blend(t.at, add(t.to, [0, lift, 0]), quick);
      t.yaw += (t.toYaw - t.yaw) * quick;
    }
    for (const c of this.chips) {
      c.age += dt;
      if (c.at[1] > .003 || c.way[1] > 0) { c.way[1] -= 3.2 * dt; c.at = add(c.at, times(c.way, dt)); c.yaw += 9 * dt; c.at[1] = Math.max(.003, c.at[1]); }
    }
    this.smoke(dt);
  }

  private smoke(dt: number) {
    const f = this.fire, d = f.drill, w = CraftYard.work, r = Math.random;
    const pad = f.step === FireStep.Strike || f.step === FireStep.Lens || f.step === FireStep.Carry && f.padded, hot = this.hotSpot;
    const much = f.step === FireStep.Strike ? .25 * f.pad.caught + .6 * d.ember : f.step === FireStep.Lens ? .9 * clamp01((f.sun.heat - 190) / 200) + .3 * d.ember : f.step === FireStep.Drill || f.step === FireStep.Palm ? clamp01((d.tip - 170) / 260) * (.4 + .6 * Math.min(1, d.rubbing)) + .5 * d.ember
      : f.step === FireStep.Carry ? .45 : f.step === FireStep.Blow ? .35 + 1.1 * d.glow * (.45 + d.breath)
      : f.step === FireStep.Lay ? 1.0 * (1 - .5 * f.flame) : f.step >= FireStep.Grow ? 1.5 * clamp01(f.burning / 1.5) * Math.max(.12, 1 - f.burning / 10) : 0;
    this.wisp += much * 17 * dt;
    for (; this.wisp >= 1; this.wisp--) {
      const grow = f.step >= FireStep.Grow, nest = this.thing('nest').at;
      const at: Vec = pad ? [w[0] + hot[0] + .003 * (r() - .5), .014, w[2] + hot[2]] : f.step === FireStep.Drill || f.step === FireStep.Palm || f.step === FireStep.Carry ? [w[0] + .004 * (r() - .5), .018, w[2] + .014] : grow ? [.09 * (r() - .5), .06, .09 * (r() - .5)] : add(nest, [.04 * (r() - .5), .03, .04 * (r() - .5)]);
      if (this.puffs.length < 64) this.puffs.push({ at, way: [.02 * (r() - .5) + .012, (grow ? .22 : .13) + .05 * r() + .10 * d.breath, .02 * (r() - .5) - .05 * d.breath], age: 0, life: (grow ? 2.0 : 1.5) * (.7 + .5 * r()), size: grow ? .035 : .010, thick: Math.min(1, .25 + .5 * much), seed: r() });
    }
    for (const q of this.puffs) { q.age += dt; q.way = [q.way[0] + .015 * dt, q.way[1] * Math.exp(-dt * .35), q.way[2]]; q.at = add(q.at, times(q.way, dt)); }
    this.puffs = this.puffs.filter(q => q.age < q.life);
  }

  // ---- the picture ----
  private aim(): Look {
    const f = this.fire, w = CraftYard.work, at = (yaw: number, pitch: number, far: number, x: number, y: number, z: number): Look => {
      const back: Vec = [Math.sin(yaw) * Math.cos(pitch), Math.sin(pitch), Math.cos(yaw) * Math.cos(pitch)], target = add(CraftYard.middle, [x, y, z]);
      const way = times(back, -1), right = unit(cross(way, [0, 1, 0]));
      return { eye: add(target, times(back, far)), right, up: cross(right, way), way };
    };
    switch (f.step) {
      case FireStep.Yard: return at(0, .76, 1.62, .11, 0, .13);
      case FireStep.Fluff: return at(.05, .78, .62, w[0], .015, w[2]);
      case FireStep.Twine: return at(0, .85, .72, w[0], .005, w[2]);
      case FireStep.Split: return at(.52, .40, .90, w[0], .13, w[2]);
      case FireStep.Notch: return at(.04, .88, .42, w[0], .010, w[2] + .01);
      case FireStep.Palm: return at(.14, .36, 1.02, w[0] + .04, .165, w[2]);
      case FireStep.Strike: return at(.16, .46, .56, w[0] + .03, .055, w[2]);
      case FireStep.Lens: return at(.10, .52, .58, w[0] + .03, .060, w[2]);
      case FireStep.Drill: return at(.14, .42, .78, w[0] + .03, .070, w[2]);
      case FireStep.Carry: return at(.12, .62, .52, w[0] + .07, .03, w[2] + .01);
      case FireStep.Blow: return at(.14, .50, .48, w[0] + .03, .125, w[2]);
      case FireStep.Lay: return at(.10, .62, 1.30, .03, .02, .14);
      case FireStep.Build: return this.free?.aim(at) ?? this.oven.aim(at) ?? this.rig.aim(at);
      default: return at(.10, .46, 1.35, .06, .08, .08);
    }
  }
  /** The eye of the game, read back from its matrices. */
  private theirs(v: Float32Array): Look {
    const row = (n: number, by: number): Vec => unit([v[n] * by, v[n + 4] * by, v[n + 8] * by]);
    return { eye: [v[32], v[33], v[34]], right: row(0, 1), up: row(1, -1), way: [-v[36], -v[37], -v[38]] };
  }
  private between(a: Look, b: Look, t: number): Look {
    const way = unit(blend(a.way, b.way, t)), right = unit(blend(a.right, b.right, t)), r = unit(sub(right, times(way, dot(right, way))));
    return { eye: blend(a.eye, b.eye, t), way, right: r, up: cross(r, way) };
  }

  private readonly counts = new Map<number, number>();
  private give(slot: number, mesh: MeshUpload) { this.upload(slot, mesh); this.counts.set(slot, mesh.indices!.length); }

  private refresh() { // meshes that change with the work
    const f = this.fire, s = this.shape, d = f.drill;
    const nest = this.thing('nest'), twine = this.thing('twine'), board = this.thing('board');
    const fluff = Math.round(f.fluff * 60) / 60, twist = Math.round(f.twine * 80) / 80, notch = Math.round(f.notch * 6) / 6;
    if (fluff !== s.fluff) { s.fluff = fluff; this.nest.shape(fluff); nest.fresh = true; }
    const heat = f.step === FireStep.Blow ? d.glow * (.50 + .45 * d.breath) : f.step === FireStep.Lay ? 1 : f.step >= FireStep.Grow ? 1.2 : 0, level = Math.round(heat * 30) / 30;
    if (level !== s.heat) { s.heat = level; this.nest.heat(level); nest.fresh = true; }
    if (twist !== s.twine) { s.twine = twist; this.twine.shape(twist); twine.fresh = true; }
    if (notch !== s.notch) { s.notch = notch; board.upload = craftParts.board(notch, f.notch >= 1); board.fresh = true; }
    const burnt = Math.round(clamp01(f.fire * 1.15) * 16) / 16;
    if (burnt !== s.burnt) {
      s.burnt = burnt;
      for (const t of this.things.values()) if (t.placed && ['leaves', 'twigs', 'wood'].includes(t.name)) {
        const c = t.upload.colors!;
        for (let i = 0; i < c.length; i += 4) { const low = Math.max(0, 1 - Math.hypot(c[i] - .5, c[i + 2] - .5) / .13); c[i + 3] = t.name === 'wood' ? burnt * (.25 + .30 * low) * (c[i] > .5 ? .35 : 1.25) : burnt * (.35 + .55 * low); }
        t.fresh = true;
      }
    }
    const s2 = f.sun, hot = this.hotSpot, lens = f.source === FireStep.Lens, warm = lens ? clamp01((s2.heat - 150) / 230) : 0, red = f.step >= FireStep.Carry ? 1 : d.ember;
    const mark = `${Math.round(warm * 10)} ${Math.round(red * 14)} ${f.pad.spots.length} ${f.pad.caught} ${Math.round(hot[0] * 400)}`;
    if (mark !== this.padMark) {
      this.padMark = mark;
      const t = this.thing('pad'), wide = .0035 + .012 * red;
      t.upload = wayParts.pad((x, z) => {
        const at = Math.exp(-(((x - hot[0]) ** 2 + (z - hot[2]) ** 2) / wide ** 2));
        let heat = Math.max(.34 * warm * Math.min(1, at * 1.6), red > 0 ? at * (.34 + .66 * red) : 0);
        if (!lens) for (const [a, b] of f.pad.spots) heat = Math.max(heat, (.30 + .25 * f.pad.caught) * Math.exp(-(((x - a) ** 2 + (z - b) ** 2) / .0022 ** 2)));
        return heat;
      });
      t.fresh = true;
    }
    const glow = f.step >= FireStep.Carry ? .95 : Math.round(d.ember * 12) / 12 * .9;
    if (glow !== s.dust) { s.dust = glow; const slot = this.extra.get('dust'); if (slot !== undefined) this.give(slot, craftParts.dust(glow)); }
    for (const t of this.things.values()) if (t.fresh) { t.fresh = false; this.give(t.slot, t.upload); }
  }

  private padMark = '';
  /** Where the pad begins to glow. */
  private get hotSpot(): Vec { const f = this.fire, s = f.pad.spots[f.pad.spots.length - 1]; return f.source === FireStep.Lens ? f.sun.burnt : s ? [s[0], 0, s[1]] : [0, 0, 0]; }
  /** The lens stands square to the sun, its handle to the right. */
  private lensAxes(): [Vec, Vec, Vec] { const y = this.sun, x = unit(sub([1, 0, .25], times(y, dot([1, 0, .25], y)))); return [x, y, cross(x, y)]; }
  private get lensAt(): Vec { const s = this.fire.sun, w = CraftYard.work; return add([w[0] + s.x, .0125, w[2]], times(this.sun, s.high)); }

  private billboards() {
    const a = this.air, k = this.look!, f = this.fire;
    a.count = 0;
    const quad = (at: Vec, right: Vec, up: Vec, color: [number, number, number, number]) => {
      if (a.count >= 90) return;
      const p = add(at, CraftYard.middle);
      [[-1, -1], [1, -1], [1, 1], [-1, 1]].forEach(([x, y], n) => {
        const q = add(p, add(times(right, x), times(up, y)));
        a.vertices.set([q[0], q[1], q[2], 0, 1, 0, x, y], (a.count * 4 + n) * 8);
        a.colors.set(color, (a.count * 4 + n) * 4);
      });
      a.count++;
    };
    const far = (p: Vec) => dot(sub(add(p, CraftYard.middle), k.eye), k.way);
    for (const q of this.puffs.sort((m, n) => far(n.at) - far(m.at))) {
      const t = q.age / q.life, s = q.size + (.05 + 1.3 * q.size) * t;
      quad(q.at, times(k.right, s), times(k.up, s), [q.seed, this.clock % 256, q.thick * smooth(t) * .8, 0]);
    }
    const tongues: { at: Vec; high: number; wide: number; strong: number; seed: number }[] = [], r = craftRandom(3);
    if (f.flame > 0) { const nest = this.thing('nest').at; for (let n = 0; n < 7; n++) { const g = n * 2.4, d = .011 * Math.sqrt(n); tongues.push({ at: add(nest, [Math.cos(g) * d, .010, Math.sin(g) * d]), high: (.07 + .07 * r()) * Math.sqrt(f.flame), wide: .020 + .012 * f.flame, strong: Math.min(1, f.flame * 1.6), seed: .05 + .13 * n }); } }
    if (f.fire > .01) for (let n = 0; n < 17; n++) { const g = n * 2.4, d = .021 * Math.sqrt(n) * (.4 + .6 * f.fire); tongues.push({ at: [Math.cos(g) * d, .012 + .02 * r(), Math.sin(g) * d], high: (.10 + .20 * r()) * (1 - .09 * Math.sqrt(n)) * (.25 + .75 * f.fire), wide: (.026 + .020 * r()) * (.5 + .5 * f.fire), strong: Math.min(1, f.fire * 2.5), seed: .01 + .057 * n }); }
    if (f.step === FireStep.Build && this.oven.roof) tongues.forEach((t, n) => { // they creep out from under the stone
      if (n % 3 === 0) { t.at = [t.at[0] * 1.6, .02, (n % 2 ? 1 : -1) * (.088 + .010 * (n % 4) / 3)]; t.high *= .62; } else { t.high = Math.min(t.high, .074 - t.at[1]); t.at[0] *= 1.5; }
    });
    for (const t of tongues.sort((m, n) => far(n.at) - far(m.at))) quad(add(t.at, [0, t.high / 2, 0]), times(k.right, t.wide), [0, t.high / 2, 0], [t.seed, this.clock % 256, t.strong, 1]);
    for (const q of f.pad.sparks) { const way = unit(q.way), at = add(CraftYard.work, q.at), life = q.age > .5 ? 1 - (q.age - .5) / .18 : 1; quad(at, times(unit(cross(way, k.way)), .0011), times(way, .004 + .008 * life), [0, 0, .35 + .65 * life, 5]); }
    if (f.step <= FireStep.Blow && this.thing('lens').shown) { // the glass, and the light it gathers
      const using = f.step === FireStep.Lens, s = f.sun, t = this.thing('lens'), cs = Math.cos(t.yaw), sn = Math.sin(t.yaw), axes = using ? this.lensAxes() : [[cs, 0, -sn], [0, 1, 0], [sn, 0, cs]] as [Vec, Vec, Vec], at = using ? this.lensAt : t.at;
      if (using && s.held) {
        const foot: Vec = [CraftYard.work[0] + s.x, .0128, CraftYard.work[2]], side = unit(cross(this.sun, k.way)), on = Math.abs(s.x) < SparkBed.wide * 1.1;
        if (!on) foot[1] = .002;
        const beam = (from: Vec, to: Vec, a1: number, b1: number, strong: number) => {
          quad(from, side, side, [0, 0, strong, 3]);
          const v = (a.count - 1) * 32, set = (n: number, p: Vec) => a.vertices.set(add(p, CraftYard.middle), v + n * 8);
          set(0, sub(from, times(side, a1))); set(1, add(from, times(side, a1))); set(2, add(to, times(side, b1))); set(3, sub(to, times(side, b1)));
        };
        const focus = sub(at, times(this.sun, SunLens.focus));
        if (s.high > SunLens.focus + .002) { beam(at, focus, SunLens.wide * .96, .002, .30); beam(focus, foot, .002, s.spot, .30); } else beam(at, foot, SunLens.wide * .96, s.spot, .30);
        quad(foot, [s.spot * 1.5, 0, 0], [0, 0, s.spot * 1.5], [0, 0, .25 + .75 * s.strong, 4]);
      }
      quad(at, times(axes[0], SunLens.wide * .97), times(axes[2], SunLens.wide * .97), [0, 0, 1, 2]);
    }
    if (!a.count) return;
    this.upload(CraftYard.first - 99, { vertexCapacity: 360, vertices: a.vertices.subarray(0, a.count * 32), indices: a.indices, colors: a.colors, tinted: true });
  }

  /** Changes the coming picture: the evening always, the yard only while it is open. */
  picture(packet: PackedScene): PackedScene {
    const now = performance.now(), dt = this.posing ? 0 : Math.min(.05, (now - (this.before || now)) / 1000);
    this.before = now;
    this.foreign ||= !this.active && !this.fire.lit && this.burning(packet.lights);
    // The last light waits for whoever still builds.
    if (this.fire.lit && (!this.active || this.dusk > .45) || this.foreign) this.dusk = Math.max(0, this.dusk - dt / 28);
    const theirs = this.theirs(packet.view);
    this.offered();
    this.beside();
    const v = this.view;
    v.set(packet.view.subarray(0, 56));
    const woods = 4 * this.forest; // see forest() in materials.ts
    // What was built stays there, and goes on swinging or falling, while the game looks at it.
    if (this.free && this.handed && !this.active) { this.free.advance(dt); this.tellHook(); this.refresh(); packet = { ...packet, transforms: this.list(packet.transforms, true) }; }
    if (!this.active && this.dusk <= 0) { this.look = theirs; if (v[39]) v[39] += woods; return { ...packet, view: v }; }
    { const s = unit([v[40], 0, v[42]]); this.sun = unit([s[0] * .62, .78, s[2] * .62]); }
    const e = this.dusk * this.dusk * (3 - 2 * this.dusk);
    if (v[39]) {
      v[39] = 1 + e + woods; // see dusk() in materials.ts
      const sun = [2.05, 1.16, .62];
      for (let n = 0; n < 3; n++) v[44 + n] += (sun[n] - v[44 + n]) * e;
      v[43] += (3.3 - v[43]) * e;
      v[47] += .21 * e;
    }
    if (!this.active) { this.look = theirs; return { ...packet, view: v }; }

    if (!this.posing) this.advance(dt);
    const aim = this.aim();
    if (this.free) this.free.plain = !!this.posing;
    if (this.posing) this.look = theirs;
    else if (this.leaving) {
      this.leaving += dt;
      const t = ease((this.leaving - .45) / .5); // the game's own eye has flown to its yard by then
      this.look = this.between(aim, theirs, t);
      if (t >= 1) { this.close(); return { ...packet, view: v }; }
    } else if (this.from) {
      this.from.t += dt / .55;
      this.look = this.between(this.from.look, aim, ease(this.from.t));
      if (this.from.t >= 1) this.from = undefined;
    } else this.look = this.between(this.look ?? aim, aim, 1 - Math.exp(-dt / .11));
    this.camera(v);
    this.refresh();
    this.billboards();
    this.words();
    return { ...packet, view: v, transforms: this.list(packet.transforms), lights: this.lamps(packet.lights), corners: packet.corners.subarray(0, 0), overlays: packet.overlays.subarray(0, 0) };
  }

  /** The game draws and heats its cut where it hangs here. */
  private tellHook() {
    const p = this.free!.moved, n = (v: number) => Math.max(0, Math.min(1023, Math.round(v * 1000)));
    if (p) this.send?.(1 << 30 | n(p[0] + .512) | n(p[1]) << 10 | n(p[2] + .512) << 20);
  }
  private burning(lights: Float32Array) {
    for (let i = 0; i < lights.length; i += 8) if (Math.hypot(lights[i] - CraftYard.middle[0], lights[i + 2] - CraftYard.middle[2]) < .4 && lights[i + 1] < .05 && lights[i + 4] > .05) return true;
    return false;
  }

  private camera(v: Float32Array) {
    const k = this.look!, x = CraftYard.lensX, y = CraftYard.lensY, d = (a: Vec) => dot(a, k.eye);
    // Whoever walks about the free yard looks past the trees that come between.
    const near = this.free && !this.from && !this.leaving ? Math.max(.02, (this.posing || this.free.eye.far) - 1.08) : .02, deep = 12 / (12 - near);
    for (let n = 0; n < 3; n++) { v[n * 4] = k.right[n] * x; v[n * 4 + 1] = -k.up[n] * y; v[n * 4 + 2] = k.way[n] * deep; v[n * 4 + 3] = k.way[n]; }
    v[12] = -d(k.right) * x; v[13] = d(k.up) * y; v[14] = -d(k.way) * deep - deep * near; v[15] = -d(k.way);
    v.set(k.eye, 32);
    v.set(times(k.way, -1), 36);
    // The sun of the game does not draw shadows out here. Its picture is laid over the yard instead.
    const to: Vec = [v[40], v[41], v[42]], side = unit(cross([0, 1, 0], to)), up = cross(to, side), m = add(CraftYard.middle, [0, .05, .15]), half = .80;
    for (let n = 0; n < 3; n++) { v[16 + n * 4] = side[n] / half; v[17 + n * 4] = up[n] / half; v[18 + n * 4] = -to[n] / 3; v[19 + n * 4] = 0; }
    v[28] = -dot(side, m) / half; v[29] = -dot(up, m) / half; v[30] = .5 + dot(to, m) / 3; v[31] = 1;
  }

  private lamps(given: Float32Array) {
    const f = this.fire, m = CraftYard.middle, d = f.drill, nest = this.thing('nest').at, t = this.clock;
    const waver = .86 + .10 * Math.sin(t * 11) * Math.sin(t * 7.3) + .07 * Math.sin(t * 23), more: number[] = [];
    const lamp = (at: Vec, range: number, power: number) => more.push(m[0] + at[0], m[1] + at[1], m[2] + at[2], range, power, power * .40, power * .105, 2);
    if (f.fire > .01) lamp(f.step === FireStep.Build && this.oven.roof ? [0, .045, .17] : [0, .17, .02], 4, 1.15 * f.fire * waver);
    const small = f.step === FireStep.Blow ? .006 * d.glow * (.4 + d.breath) : f.step >= FireStep.Lay ? .10 * f.flame * waver : 0;
    if (small > .0005) lamp(add(nest, [0, .07, .02]), 1.5, small);
    if (f.step === FireStep.Strike && f.pad.flash > .05) lamp(add(CraftYard.work, [.01, .07, .05]), 1.2, .035 * f.pad.flash);
    if (f.step === FireStep.Lens && f.sun.held) lamp(add(CraftYard.work, [f.sun.x, .035, .01]), .8, .0035 * f.sun.strong);
    if (!more.length) return given;
    if (this.handed) { // the same fire, as the game lights it
      const own: number[] = [];
      for (let i = 0; i < given.length; i += 8) if (Math.hypot(given[i] - m[0], given[i + 2] - m[2]) > .4) own.push(...given.subarray(i, i + 8));
      given = new Float32Array(own);
    }
    const keep = Math.min(given.length, 128 - more.length);
    if (this.lights.length !== keep + more.length) this.lights = new Float32Array(keep + more.length);
    this.lights.set(given.subarray(0, keep)); this.lights.set(more, keep);
    return this.lights;
  }

  private list(given: Float32Array, only = false) {
    const f = this.fire, w = CraftYard.work, d = f.drill, rows: { slot: number; count: number; material: number; shadow: number; m: number[] }[] = [];
    const turn = (yaw: number, roll = 0, lean = 0): [Vec, Vec, Vec] => { // about y last, then the long axis up, then about x
      const [cy, sy, cr, sr, cl, sl] = [Math.cos(yaw), Math.sin(yaw), Math.cos(roll), Math.sin(roll), Math.cos(lean), Math.sin(lean)];
      const y = (p: Vec): Vec => [p[0] * cy + p[2] * sy, p[1], -p[0] * sy + p[2] * cy];
      return [y([cl, sl, 0]), y([-sl * cr, cl * cr, sr]), y([sl * sr, -cl * sr, cr])];
    };
    const put = (slot: number, at: Vec, axes: [Vec, Vec, Vec] = turn(0), size: Vec = [1, 1, 1], chosen = false, shadow = true, material = CraftYard.material + (chosen ? 1 : 0)) => {
      const [x, y, z] = [times(axes[0], size[0]), times(axes[1], size[1]), times(axes[2], size[2])], p = add(at, CraftYard.middle);
      rows.push({ slot, count: this.counts.get(slot) ?? 0, material, shadow: +shadow, m: [...x, 0, ...y, 0, ...z, 0, ...p, 1] });
    };
    const extra = (id: string, make: () => MeshUpload) => { let slot = this.extra.get(id); if (slot === undefined) { slot = CraftYard.first - 100 - this.extra.size; this.extra.set(id, slot); this.give(slot, make()); } return slot; };
    const stand = () => this.place = (id, level, make, at, axes, chosen, shadow) => {
      const slot = extra('rig-' + id, make);
      if ((this.levels.get(id) ?? level) !== level) this.give(slot, make());
      this.levels.set(id, level);
      put(slot, at, axes, [1, 1, 1], chosen, shadow);
    };
    if (only) { stand(); this.free!.paint(); return this.pack(given, rows); }
    const offers = wayOffers[this.proposal].shine;
    const next = f.next, yard = f.step === FireStep.Yard, working = f.step >= FireStep.Palm && f.step <= FireStep.Drill || f.step === FireStep.Carry || f.step === FireStep.Blow;
    for (const t of this.things.values()) {
      if (!t.shown) continue;
      const wanted = yard && !this.held && !t.placed && (t.name === next || !next && offers.includes(t.name) || next === 'flint' && (t.name === 'pyrite' || t.name === 'pad') || next === 'cord' && (t.name === 'fibre' || t.name === 'bow') || next === 'drill' && ['bow', 'board', 'spindle', 'press'].includes(t.name))
        || f.step === FireStep.Lay && t.id === 'nest' || f.step === FireStep.Grow && t.name === 'wood' && !t.placed && f.wood < 3;
      let at = t.at, axes = turn(t.yaw, t.roll, t.lean), size = t.size;
      if (f.step === FireStep.Split && t.name === 'billet') { const a = t.id === 'halfA' ? -1 : 1; at = add(at, [a * .011 * this.cleft, 0, 0]); axes = turn(t.yaw, 0, .10 * this.cleft); }
      if (t.id === 'knife' && f.step === FireStep.Split) {
        const p = this.pointer, up = p && p.fall >= 0 ? clamp01(1 - (p.y - .22) / .30) : p ? 0 : .5;
        at = [w[0], .21 - .17 * this.cleft + .09 * up, w[2] - .060]; axes = turn(Math.PI / 2, 0, 0);
      } else if (t.id === 'knife' && f.step === FireStep.Notch) { at = [w[0] + (this.pointer ? this.knife[0] - w[0] : .010), .016, this.pointer ? this.knife[2] : w[2] + .030]; axes = turn(2.5, .35, -.25); }
      if (t.id === 'twine' && f.step === FireStep.Twine) axes = turn(t.yaw);
      if (t.id === 'spindle' && f.step === FireStep.Drill) axes = turn(t.yaw - d.turn);
      if (t.id === 'bow' && f.step === FireStep.Drill) { at = [w[0] + d.bow, .010 + .100 * ease(f.since / .4), w[2]]; axes = turn(0); t.at = at; }
      if (t.id === 'stalk' && f.step === FireStep.Palm) axes = turn(t.yaw - d.turn);
      if (t.id === 'flint' && f.step === FireStep.Strike) {
        const p = this.pointer, down = p ? clamp01((p.y - .22) / .36) : .12, sway = p ? Math.max(-.02, Math.min(.02, (p.x - p.downX) * .2)) : 0;
        this.flint = blend(this.flint, [w[0] + .030 + sway, .175 - .135 * down, w[2] - .026], .5); at = this.flint; axes = turn(.2, .25, 0); t.at = at;
      }
      if (t.id === 'lens' && f.step === FireStep.Lens) { at = this.lensAt; axes = this.lensAxes(); t.at = at; }
      if (t.id === 'pad' && f.padded && f.step >= FireStep.Carry) {
        if (f.step >= FireStep.Grow) continue;
        const u = f.step === FireStep.Carry ? ease(this.carried) : 1;
        at = add(blend([w[0], 0, w[2]], add(this.thing('nest').at, [0, .012, 0]), u), [0, .05 * Math.sin(Math.PI * u), 0]); size = [1 - .25 * u, 1, 1 - .25 * u];
      }
      if (f.step > FireStep.Drill && f.step < FireStep.Lay && f.since < .02) this.aside();
      if (f.step === FireStep.Build && !t.placed && t.id !== 'sheet' && t.at[2] > 1.4) continue;
      if (t.id === 'nest' && f.step >= FireStep.Grow) { const gone = clamp01(f.burning / 6); if (gone >= 1) continue; size = [1 - .3 * gone, 1 - .75 * gone, 1 - .3 * gone]; }
      if (t.id === 'leaves' && f.fire > 0) size = [1, 1 - .8 * clamp01(f.burning / 9), 1];
      if (t.name === 'twigs' && f.step === FireStep.Build && this.oven.roof) size = [1.1, .46, 1.1];
      put(t.slot, at, axes, size, wanted && !working);
      if (t.id === 'bow' && f.strung) this.cords(at, axes, f.step === FireStep.Drill && f.since > .35, put, extra);
    }
    if (f.split >= 1 && f.notch >= 1 && f.step < FireStep.Grow && !(f.padded && f.step >= FireStep.Palm)) put(extra('tray', craftParts.tray), [w[0], 0, w[2]]);
    const lump = Math.cbrt(Math.min(1.4, d.dust / .10));
    if (f.step === FireStep.Strike) put(extra('rest', wayParts.rest), add(w, [SparkBed.strikeAt[0] - .012, 0, -.040]));
    if (f.step === FireStep.Palm) put(extra('palms', () => craftParts.ring(.021)), [w[0], .050 + .315 * d.high, w[2]], turn(0), [1, 1, 1], false, false);
    if (lump > .05 && !f.padded && f.step >= FireStep.Palm && f.step <= FireStep.Carry) {
      const nest = this.thing('nest').at, t = f.step === FireStep.Carry ? ease(this.carried) : 0, at = add(blend([w[0], .004, w[2] + .0235], add(nest, [0, .016, 0]), t), [0, .05 * Math.sin(Math.PI * t), 0]);
      put(extra('dust', () => craftParts.dust(0)), at, turn(0), [1.25 * lump, 1.25 * lump, 1.25 * lump]);
    }
    this.chips.forEach(c => c.kind === 4 && c.age > .9 || put(extra('chip' + c.kind, () => c.kind === 3 ? craftParts.clod() : c.kind === 4 ? craftParts.spark() : craftParts.chip(c.kind + 1)), c.at, turn(c.yaw)));
    // Where things may go shines softly: the place in the ring, the hearth, or the free place in front.
    const held = this.held?.thing, hearth = held && ['leaves', 'twigs', 'wood'].includes(held.name);
    if (held?.name === 'stone') { for (let n = 0; n < 6; n++) if (!this.taken.has(n)) put(extra('spot', () => craftParts.ring(.055)), add(CraftYard.slotAt(n), [0, .004, 0]), turn(0), [1, 1, 1], false, false); }
    else if (hearth || held?.id === 'nest' && f.step === FireStep.Lay) put(extra('hearth', () => craftParts.ring(.10)), [0, .006, 0], turn(0), [1, 1, 1], false, false);
    else if (held) put(extra('hearth', () => craftParts.ring(.10)), [w[0], .006, w[2]], turn(0), [1.2, 1, 1], false, false);
    if (f.step === FireStep.Notch && f.notch < 1) put(extra('mark', () => craftParts.ring(.013)), [w[0], .0175, w[2] + .013], turn(0), [1, 1, 1], false, false);
    if (f.step === FireStep.Build) {
      stand();
      if (this.free) this.free.paint(); else { this.rig.paint(); this.oven.paint(); }
    }
    const pit = f.step === FireStep.Build && this.oven.begun === 'pit';
    put(pit ? extra('earthPit', () => craftParts.earth(true)) : extra('earth', () => craftParts.earth()), [0, -.0016, 0], turn(0), [1.03, 1, 1.03], false, false, CraftYard.material - 1);
    if (this.air.count) { this.counts.set(CraftYard.first - 99, this.air.count * 6); rows.push({ slot: CraftYard.first - 99, count: this.air.count * 6, material: CraftYard.material + 2, shadow: 0, m: [1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1] }); }

    return this.pack(given, rows);
  }
  private pack(given: Float32Array, rows: { slot: number; count: number; material: number; shadow: number; m: number[] }[]) {
    const size = given.length + rows.length * 20;
    if (this.transforms.length !== size) this.transforms = new Float32Array(size);
    const out = this.transforms, ints = new Int32Array(out.buffer);
    out.set(given);
    for (let at = 0; at < given.length; at += 20) if (this.old && Math.abs(ints[at]) === this.old && this.active || this.active && this.handed && !this.leaving && (ints[at + 1] === this.ids.flame || ints[at + 1] === this.ids.smoke)) ints[at + 2] = 0;
    rows.forEach((r, n) => { const at = given.length + n * 20; ints[at] = r.slot; ints[at + 1] = r.material; ints[at + 2] = r.count; ints[at + 3] = r.shadow; out.set(r.m, at + 4); });
    return out;
  }

  private offering = 0;
  private get offer() { return Math.floor(this.offering / 5) % 4; }
  private place?: RigBench['draw'];
  private paintRig(...all: Parameters<RigBench['draw']>) { this.place?.(...all); }

  /** The bow and the spindle are put down beside the board once the ember is there. */
  private aside() {
    const f = this.fire, w = CraftYard.work, set = (id: string, at: Vec, yaw: number, lean = 0) => { const t = this.thing(id); t.to = at; t.toYaw = yaw; t.lean = lean; };
    if (f.source === FireStep.Palm) return set('stalk', [-.10, .007, w[2] + .10], .1, -Math.PI / 2);
    if (f.source === FireStep.Strike) { set('pyrite', [-.10, .019, w[2] + .07], .4); return set('flint', [-.16, .016, w[2] + .02], .9); }
    if (f.source === FireStep.Lens) return set('lens', [-.13, .006, w[2] + .06], 2.4);
    set('bow', [-.12, .010, w[2] + .10], .12); set('spindle', [-.20, .009, w[2] + .05], .4, -Math.PI / 2); set('press', [-.16, 0, w[2] - .03], .3);
  }

  private cords(hold: Vec, axes: [Vec, Vec, Vec], wound: boolean, put: (slot: number, at: Vec, axes: [Vec, Vec, Vec]) => void, extra: (id: string, make: () => MeshUpload) => number) {
    const w = CraftYard.work, tip = (x: number): Vec => add(hold, add(times(axes[0], x), times(axes[2], .036))), unitCord = extra('cord', () => craftParts.cord([0, 0, 0], [1, 0, 0]));
    const line = (a: Vec, b: Vec) => { const way = sub(b, a), side = unit(cross([0, 1, 0], way)); put(unitCord, a, [way, unit(cross(way, side)), side]); };
    const middle: Vec = [w[0], .113, w[2]];
    if (wound) { line(tip(-.240), add(middle, [0, -.0035, .0097])); line(add(middle, [0, .0035, -.0097]), tip(.240)); put(extra('coil', craftParts.coil), middle, [[1, 0, 0], [0, 1, 0], [0, 0, 1]]); }
    else line(tip(-.240), tip(.240));
  }

  private words() {
    const f = this.fire, gauge0 = this.free?.gauge, text = gauge0 ? gauge0.text + (gauge0.full >= 1 ? '　十分' : '') : this.caption();
    if (this.shown !== text) { this.shown = text; this.hint.textContent = text; }
    if (this.free) {
      const off = !!this.leaving, game = !!this.free.game, go = game ? 'この台で焼く' : '肉を取りに行く';
      this.hint.hidden = !text || off; this.back.hidden = this.show.hidden = this.more.hidden = off; const gauge = off ? undefined : gauge0; this.lungs.hidden = !gauge; if (gauge) (this.lungs.firstElementChild as HTMLElement).style.width = gauge.full * 100 + '%'; this.back.textContent = '鹿に戻る';
      this.cook.hidden = off || !(game ? this.free.loaded : this.free.stands);
      if (this.cook.textContent !== go) this.cook.textContent = go;
      const show = this.guide!.update(off || !!this.from, !!this.pointer), on = this.free.left?.rod.at(.5); // the hand that shows something, or keeps something from falling
      this.hand.toggleAttribute('hidden', !show && !on);
      if (show) { this.hand.style.transform = `translate(${show.x - 34}px, ${show.y - 8}px) scale(${show.press ? .92 : 1.08})`; this.hand.style.opacity = String(show.clear); }
      else if (on) { const [x, y] = this.onScreen(on); this.hand.style.transform = `translate(${x * 1920 - 34}px, ${y * 1080 - 8}px) scale(.8)`; this.hand.style.opacity = '.75'; }
      this.hand.classList.toggle('press', !!show?.press);
      return;
    }
    const build = f.step === FireStep.Build, free = build && !this.rig.busy && !this.oven.busy && !this.leaving && !this.leaveSoon && !this.inPit.state;
    this.cook.hidden = !free || !this.made;
    const way = this.rig.done === 'pole' ? '鹿をくくって焼く' : '肉を取りに行く';
    if (this.cook.textContent !== way) this.cook.textContent = way;
    this.more.hidden = !free;
    const other = this.oven.begun !== 'none' ? '元に戻す' : this.rigged ? '台をほどく' : '石や葉も使う';
    if (this.more.textContent !== other) this.more.textContent = other;
    this.back.hidden = f.lit && !build || !!this.leaving || build && !this.rig.busy && !this.oven.busy && this.made > 1 || !!this.leaveSoon;
    this.back.textContent = f.step !== FireStep.Yard && f.step < FireStep.Carry || build && (this.rig.busy || this.oven.busy) ? '手を止める' : '鹿に戻る';
    const lesson = this.leaving ? undefined : this.lesson();
    this.show.hidden = !lesson;
    this.lungs.hidden = f.step !== FireStep.Blow;
    if (!this.lungs.hidden) (this.lungs.firstElementChild as HTMLElement).style.width = f.drill.air * 100 + '%';
    const on = !!lesson && !this.pointer && !this.from && (this.asked || !this.taught.has(lesson.what)) && this.quiet > .9;
    this.hand.toggleAttribute('hidden', !on); // an SVG has no `hidden` property
    if (!on) return;
    const t = (this.quiet - .9) / 2.4 % 1, [at, press] = lesson.path(t), [x, y] = this.onScreen(at);
    this.hand.style.transform = `translate(${x * 1920 - 34}px, ${y * 1080 - 8}px) scale(${press ? .92 : 1.08})`;
    this.hand.classList.toggle('press', press);
    this.hand.style.opacity = String(Math.min(1, t * 9, (1 - t) * 9) * .85);
  }
}
const smooth = (t: number) => Math.min(1, t * 6) * (1 - t) ** 1.3;
