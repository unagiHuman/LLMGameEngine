// What a hand needs to see in the free yard: what is chosen, the handles and the pad that turn it, and a lesson. The lesson
// never does anything and opens nothing: it only says which of the same few moves to make now, with what, and how far.
// It looks at what stands there instead of counting steps, so another order, or another stand, is not held back.
type Show = { x: number; y: number; press: boolean; clear: number };
/** Where the showing hand goes: a place in the yard, one on the picture, or an element. */
type Point = Vec | HTMLElement | { x: number; y: number };
/** `path`: where the hand takes hold, and how it moves from there. `move` tells the three moves apart for the check. */
type FreeLesson = { no: number; move: 'look' | 'touch' | 'carry' | 'turn' | 'whittle' | 'pound' | 'wind' | 'press'; text: string; path: Point[]; body?: FreeBody; aim?: Vec; pulse?: HTMLElement };

class FreeGuide {
  /** Radians for every unit of the 1920 wide picture. */
  static readonly turning = .0075;
  private readonly pad: HTMLElement;
  private readonly grips: HTMLElement[];
  private readonly name: HTMLElement;
  private readonly panel: HTMLElement;
  private readonly card: HTMLElement;
  private readonly teach: HTMLButtonElement;
  private readonly cook: HTMLButtonElement;
  private readonly leave: HTMLButtonElement;
  private readonly edge: SVGSVGElement;
  private readonly land: SVGSVGElement;
  private learning = false;
  private looked = -1; // how far the eye had gone when the lesson began
  private asked: boolean;
  private shown = '';
  private since = 0;
  private pulse?: HTMLElement;
  private finger?: { id: number; x: number; y: number };
  private static readonly steps = 7;
  private readonly end = new AbortController();

  constructor(private readonly free: FreeCraft, root: HTMLElement, private readonly onScreen: (p: Vec) => [number, number]) {
    const get = <T extends HTMLElement>(id: string) => root.querySelector<T>('#' + id)!;
    this.pad = get('craftPad'); this.name = get('craftName'); this.panel = get('craftLesson'); this.card = get('craftCard'); this.teach = get('craftTeach'); this.cook = get('craftCook'); this.leave = get('craftDrop'); this.edge = root.querySelector<SVGSVGElement>('#craftEdge')!; this.land = root.querySelector<SVGSVGElement>('#craftLand')!;
    this.grips = Array.from(root.querySelectorAll<HTMLElement>('.craftGrip'));
    this.asked = FreeGuide.kept;
    const [yes, no] = Array.from(this.card.querySelectorAll('button')), { signal } = this.end, pad = this.pad;
    yes.addEventListener('click', () => this.begin(), { signal });
    no.addEventListener('click', () => this.never(), { signal });
    this.teach.addEventListener('click', () => this.learning ? this.stop() : this.begin(), { signal });
    this.leave.addEventListener('click', () => this.free.drop(), { signal });
    pad.addEventListener('pointerdown', e => { if (this.finger) return; e.preventDefault(); try { pad.setPointerCapture(e.pointerId); } catch { /* already lifted */ } this.finger = { id: e.pointerId, x: e.clientX, y: e.clientY }; pad.classList.add('held'); this.free.roll(true); }, { signal });
    pad.addEventListener('pointermove', e => {
      const f = this.finger;
      if (f?.id !== e.pointerId) return;
      const k = pad.offsetWidth / pad.getBoundingClientRect().width * FreeGuide.turning;
      this.free.turn((e.clientX - f.x) * k, (f.y - e.clientY) * k);
      f.x = e.clientX; f.y = e.clientY;
    }, { signal });
    const off = () => { if (!this.finger) return; this.finger = undefined; pad.classList.remove('held'); this.free.roll(false); };
    for (const kind of ['pointerup', 'pointercancel'] as const) window.addEventListener(kind, e => { if (this.finger?.id === e.pointerId) off(); }, { signal });
    window.addEventListener('blur', off, { signal });
    pad.addEventListener('contextmenu', e => e.preventDefault(), { signal });
  }
  remove() { this.end.abort(); this.hide(); }

  private static get kept() { try { return localStorage.getItem('wild-free-taught') === '1'; } catch { return false; } }
  private never() { this.asked = true; try { localStorage.setItem('wild-free-taught', '1'); } catch { /* it asks again next time */ } }
  private begin() { this.never(); this.learning = true; this.free.drop(); this.looked = this.free.looked; }
  private stop() { this.learning = false; this.free.shine = this.free.aimAt = undefined; }

  /** Once a picture. Returns where the showing hand is. */
  update(off: boolean, pressed: boolean): Show | undefined {
    if (off) { this.hide(); return; }
    const f = this.free;
    if (f.touched && !this.asked) this.asked = true; // whoever begins needs no question
    this.card.hidden = this.asked || this.learning;
    this.teach.hidden = !this.card.hidden;
    const word = this.learning ? '教わるのをやめる' : '教わる'; if (this.teach.textContent !== word) this.teach.textContent = word;
    this.pad.hidden = !f.canTurn && !this.finger;
    this.leave.hidden = !f.byFinger || f.holds || !!this.finger || !f.chosen && !f.picked;
    this.outline(); this.landing();
    const grips = f.grips;
    this.grips.forEach((g, n) => { const at = grips[n]?.at; g.hidden = !at; if (at) g.style.transform = `translate(${at[0] * 1920}px, ${at[1] * 1080}px)`; });
    const named = f.named;
    this.name.hidden = !named;
    if (named) { const [x, y] = this.onScreen(named.at); if (this.name.textContent !== named.text) this.name.textContent = named.text; this.name.style.transform = `translate(${x * 1920}px, ${y * 1080 - (named.covered ? 130 : 40)}px) translate(-50%, -100%)`; }

    const now = performance.now() / 1000, l = this.learning ? this.lesson() : undefined;
    f.shine = l?.body; f.aimAt = l?.aim;
    this.panel.hidden = !l;
    if (this.pulse !== l?.pulse) { this.pulse?.classList.remove('pulse'); this.pulse = l?.pulse; this.pulse?.classList.add('pulse'); }
    if (!l) return;
    const text = l.no + l.text;
    if (text !== this.shown) { this.shown = text; this.since = now; this.panel.replaceChildren(Object.assign(document.createElement('small'), { textContent: `焼く台を作る　${l.no} / ${FreeGuide.steps}` }), l.text); }
    this.panel.style.opacity = f.holds ? '.5' : ''; // the work may be behind it
    if (pressed || this.finger || f.holds) { this.since = now; return; }
    const wait = now - this.since - .6, all = l.path.map(p => this.place(p));
    if (!all.length || wait < 0) return;
    // It takes hold, goes along the path at an even pace, and lets go.
    const legs = all.slice(1).map((p, n) => Math.hypot(p.x - all[n].x, p.y - all[n].y)), far = legs.reduce((a, b) => a + b, 0), long = far ? 1.6 + Math.min(3.6, far / 420) : 1.8, t = wait / long % 1;
    let go = clamp01((t - .22) / .60) * far, n = 0;
    while (n < legs.length - 1 && go > legs[n]) go -= legs[n++];
    const a = all[n], c = all[n + 1] ?? a, e = legs[n] ? clamp01(go / legs[n]) : 0;
    return { x: a.x + (c.x - a.x) * e, y: a.y + (c.y - a.y) * e, press: far ? t > .14 && t < .88 : t > .4 && t < .6, clear: Math.min(1, t * 9, (1 - t) * 9) * .9 };
  }
  /** A white edge about what was chosen. It lies over the picture, so that the smallest thing shows, and what stands before something does not hide it. */
  private outline() {
    const on = this.free.edge; this.edge.toggleAttribute('hidden', !on);
    if (!on) return;
    const d = on.lines.map(l => 'M' + l.map(p => p.map(v => v.toFixed(1)).join(' ')).join('L')).join(''), wide = on.wide + 8;
    this.edge.querySelectorAll('path').forEach((p, n) => { p.setAttribute('d', d); p.setAttribute('stroke-width', String(wide + [0, 18, 12][n])); });
  }
  /** Where it comes down when the hand lets go. */
  private landing() {
    const d = this.free.lands.map(l => 'M' + l.map(p => p.map(v => v.toFixed(1)).join(' ')).join('L') + 'Z').join('');
    this.land.toggleAttribute('hidden', !d);
    if (d) this.land.querySelectorAll('path').forEach(p => p.setAttribute('d', d));
  }
  private hide() { this.land.toggleAttribute('hidden', true);  this.edge.toggleAttribute('hidden', true); for (const e of [this.pad, this.leave, this.name, this.panel, this.card, this.teach, ...this.grips]) e.hidden = true; }
  private place(p: Point): { x: number; y: number } {
    if (Array.isArray(p)) { const [x, y] = this.onScreen(p); return { x: x * 1920, y: y * 1080 }; }
    return p instanceof HTMLElement ? { x: p.offsetLeft + p.offsetWidth * .5, y: p.offsetTop + p.offsetHeight * .62 } : p;
  }

  // ---- the lesson ----
  /** The same work for a finger, which first chooses and then moves from a place beside the thing. */
  private lesson(): FreeLesson | undefined {
    const l = this.plan(), f = this.free;
    if (!l || !FreeGuide.coarse || !l.path.length) return l;
    const name = /([^。]*?)をつかんで、/.exec(l.text)?.[1];
    if (!name) return l;
    const has = l.move === 'whittle' ? f.picked?.kind === 'knife' : l.move === 'wind' ? f.picked?.kind === 'vine' : f.chosen === l.body, more = l.text.slice(0, l.text.indexOf(name));
    if (!has && !f.holds) return { no: l.no, move: 'touch', text: `${more}${name}に触って、選ぶ。白い縁が付く`, path: [l.path[0]], body: l.move === 'whittle' ? undefined : l.body };
    const all = l.path.map(p => this.place(p)), fits = (x: number, y: number) => all.every(p => p.x + x > 20 && p.x + x < 1900 && p.y + y > 20 && p.y + y < 1060) && !(all[0].x + x < 400 && all[0].y + y > 420) && !(all[0].x + x > 1560 && (all[0].y + y < 440 || all[0].y + y > 900));
    const [x, y] = [[0, 190], [-170, 110], [170, 110], [-210, 0], [210, 0], [0, -190], [-320, -60], [320, -60]].find(([x, y]) => fits(x, y)) ?? [0, 0];
    return { ...l, text: l.text.replace(`${name}をつかんで、`, `離れた所をなぞって、${name.replace('の真ん中', '')}を動かす。`).replace('つかんだまま', '指を離さずに'), path: all.map(p => ({ x: p.x + x, y: p.y + y })) };
  }
  private plan(): FreeLesson | undefined {
    const f = this.free, w = f.world, cook = this.cook.hidden ? [] : [this.cook], game = f.game?.body;
    if (game) {
      const bar = w.bodies.filter(b => b.kind === 'stick').find(b => f.look(b).cradled) ?? w.bodies.find(b => b.kind === 'stick' && !w.lying(b)), at = game.grains[0].x;
      if (!game.string || f.hand?.body === game && !f.pulls) return { no: 6, move: 'carry', text: '肉をつかんで、渡した棒の上まで運ぶ。離すと吊るせる', path: bar ? [at, bar.rod.at(.5)] : [at], body: game };
      if (f.room > .03) return { no: 7, move: 'carry', text: '吊るした肉をつかんで、炎のすぐ上まで、まっすぐ下へ引く', path: [at, sub(at, [0, f.room, 0])], body: game };
      return { no: 7, move: 'press', text: 'ちょうどよい高さ。「この台で焼く」を押す', path: cook, pulse: cook[0] };
    }
    if (f.looked - this.looked < .30) return { no: 1, move: 'look', text: `何もない所をなぞると、まわりを見渡せる。${FreeGuide.coarse ? '2 本の指で広げる' : 'ホイールを回す'}と近づく`, path: [{ x: 400, y: 370 }, { x: 570, y: 370 }] };
    const forks = w.bodies.filter(b => b.kind === 'fork'), bars = w.bodies.filter(b => b.kind === 'stick' && b.long > .74).sort((a, b) => b.long - a.long), laid = w.bodies.find(b => b.kind === 'stick' && f.look(b).cradled);
    if (!laid || f.hand?.body === laid) {
      const set = (b: FreeBody) => f.look(b).upright && Math.hypot(b.grains[0].x[0], b.grains[0].x[2]) > .20 && Math.hypot(b.grains[0].x[0], b.grains[0].x[2]) < .50;
      const ready = (b: FreeBody) => set(b) && (b.plant?.depth ?? 0) >= FreeCraft.deep, done = forks.filter(ready);
      if (done.length < 2) {
        const open = forks.filter(b => !ready(b)), rank = (b: FreeBody) => (b === f.chosen ? 1 : 0) + 2 * b.sharp[0] + (f.look(b).upright ? 4 : 0), b = open.sort((p, q) => rank(q) - rank(p))[0];
        return b && this.post(b, done[0], set(b));
      }
      return this.beam(bars.find(b => b === f.chosen) ?? bars[0], forks);
    }
    const bound = Math.max(0, ...w.lashes.filter(l => l.a.rod.body === laid || l.b.rod.body === laid).map(l => l.wraps)), spot = f.crossing(laid);
    if (spot && (bound < 3 || f.using === 'vine')) {
      const v = f.vine, c = this.place(spot), ring = Array.from({ length: 31 }, (_, n) => ({ x: c.x + 62 * Math.cos(n * TAU / 12), y: c.y + 62 * Math.sin(n * TAU / 12) }));
      return { no: 5, move: 'wind', text: '蔓をつかんで、棒が重なった所へ。つかんだまま、そのまわりをぐるぐる 2 周まわす', path: v ? [v.at, c, ...ring] : [], aim: undefined };
    }
    return { no: 5, move: 'press', text: 'これで台ができた。「肉を取りに行く」を押して、焼く肉を切ってこよう', path: cook, pulse: cook[0] };
  }
  static get coarse() { return matchMedia('(pointer: coarse)').matches; }
  private post(b: FreeBody, other: FreeBody | undefined, set: boolean): FreeLesson {
    const f = this.free, no = other ? 3 : 2, more = other ? 'もう 1 本も同じ。' : '', at = f.look(b), mid = b.rod.at(.5);
    if (b.sharp[0] < .9 && !at.upright) {
      const p = b.rod.at(.13 / b.long), q = b.rod.at(.01);
      return { no, move: 'whittle', text: `${more}ナイフをつかんで、二又の棒の切り口の端を、棒に沿って往復させる。目盛りがいっぱいになるまで`, path: [f.knife.at, p, q, p, q, p, q], body: b };
    }
    if (!at.upright || f.rolls) {
      if (b !== f.chosen) return { no, move: 'touch', text: `${more}とがらせた棒に触って、選ぶ`, path: [mid], body: b };
      const c = { x: this.pad.offsetLeft + this.pad.offsetWidth / 2, y: this.pad.offsetTop + this.pad.offsetHeight / 2 };
      return { no, move: 'turn', text: `${more}「回す」の板を、棒がまっすぐ立つまで、上へなぞる`, path: [{ x: c.x, y: c.y + 70 }, { x: c.x, y: c.y - 170 }], body: b, pulse: this.pad };
    }
    const x = other ? -Math.sign(other.grains[0].x[0] || 1) * .33 : b.grains[0].x[0] < 0 ? -.33 : .33;
    if (!set || f.hand?.body === b) return { no, move: 'carry', text: `${more}立てた棒をつかんで、火の${x > 0 ? '右' : '左'}の光る輪まで運ぶ`, path: [mid, [x, mid[1], 0]], body: b, aim: [x, .006, 0] };
    const head = f.head(b), stones = f.world.bodies.filter(o => o.kind === 'stone'), far = (o: FreeBody) => Math.hypot(...sub(o.grains[0].x, b.grains[0].x)), stone = f.chosen?.kind === 'stone' ? f.chosen : stones.sort((p, q) => far(p) - far(q))[0], up = add(head, [0, .16, 0]), down = add(head, [0, -.02, 0]);
    return { no, move: 'pound', text: `${more}石をつかんで、棒の頭の上へ。上げて、下ろす。目盛りがいっぱいになるまでくり返す`, path: [stone.grains[0].x, up, down, up, down, up, down], body: stone };
  }
  private beam(b: FreeBody | undefined, forks: FreeBody[]): FreeLesson | undefined {
    if (!b) return;
    const f = this.free, [p, q] = forks.filter(o => f.look(o).upright).map(o => f.cradleOf(o)), mid = b.rod.at(.5);
    if (!p || !q) return;
    const a = b.rod.way, c = sub(q, p), side = a[0] * c[2] - a[2] * c[0], on = a[0] * c[0] + a[2] * c[2], off = Math.atan(side / (Math.abs(on) < 1e-6 ? 1e-6 : on)); // the shorter way round
    if (Math.abs(off) > .30) {
      if (b !== f.chosen) return { no: 4, move: 'touch', text: '長い棒に触って、選ぶ', path: [mid], body: b };
      const o = { x: this.pad.offsetLeft + this.pad.offsetWidth / 2, y: this.pad.offsetTop + this.pad.offsetHeight / 2 };
      return { no: 4, move: 'turn', text: `「回す」の板を、${off > 0 ? '右' : '左'}へなぞる。2 本の二又に渡せる向きになるまで`, path: [o, { x: o.x + off / FreeGuide.turning, y: o.y }], body: b, pulse: this.pad };
    }
    return { no: 4, move: 'carry', text: '長い棒の真ん中をつかんで、2 本の二又の上まで運ぶ', path: [mid, blend(p, q, .5)], body: b };
  }
}
