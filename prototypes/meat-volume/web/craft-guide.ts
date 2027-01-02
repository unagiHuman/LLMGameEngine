// What a hand needs to see in the free yard: handles and buttons about the chosen thing, and a lesson that looks at what
// stands there instead of counting steps. Whoever builds in another order, or something else, is not held back.
type Show = { x: number; y: number; press: boolean; clear: number };
/** Where the showing hand begins and ends: a place in the yard, or a button. */
type Point = Vec | HTMLElement | { x: number; y: number };
type FreeLesson = { no: number; text: string; from?: Point; to?: Point; body?: FreeBody; aim?: Vec; button?: HTMLElement; long?: boolean };

class FreeGuide {
  private readonly acts: HTMLElement;
  private readonly spins: HTMLElement;
  private readonly grips: HTMLElement[];
  private readonly name: HTMLElement;
  private readonly panel: HTMLElement;
  private readonly card: HTMLElement;
  private readonly teach: HTMLButtonElement;
  private readonly cook: HTMLButtonElement;
  private buttons: { text: string; on: HTMLButtonElement }[] = [];
  private learning = false;
  private looked = -1; // how far the eye had gone when the lesson began
  private asked: boolean;
  private shown = '';
  private since = 0;
  private pulse?: HTMLElement;
  private static readonly steps = 7;
  private readonly end = new AbortController();

  constructor(private readonly free: FreeCraft, root: HTMLElement, private readonly onScreen: (p: Vec) => [number, number]) {
    const get = <T extends HTMLElement>(id: string) => root.querySelector<T>('#' + id)!;
    this.acts = get('craftActs'); this.spins = get('craftSpin'); this.name = get('craftName'); this.panel = get('craftLesson'); this.card = get('craftCard'); this.teach = get('craftTeach'); this.cook = get('craftCook');
    this.grips = Array.from(root.querySelectorAll<HTMLElement>('.craftGrip'));
    this.asked = FreeGuide.kept;
    const [yes, no] = Array.from(this.card.querySelectorAll('button')), { signal } = this.end;
    yes.addEventListener('click', () => this.begin(), { signal });
    no.addEventListener('click', () => this.never(), { signal });
    this.teach.addEventListener('click', () => this.learning ? this.stop() : this.begin(), { signal });
    this.spins.querySelectorAll('button').forEach((b, n) => {
      b.addEventListener('pointerdown', e => { e.preventDefault(); this.free.spin(n ? 1 : -1); }, { signal });
      b.addEventListener('contextmenu', e => e.preventDefault(), { signal });
    });
    for (const kind of ['pointerup', 'pointercancel'] as const) window.addEventListener(kind, e => { if (this.spinner === e.pointerId) { this.spinner = undefined; this.free.spin(0); } }, { signal });
    window.addEventListener('blur', () => this.free.spin(0), { signal });
    this.spins.addEventListener('pointerdown', e => { this.spinner = e.pointerId; }, { signal });
  }
  private spinner?: number;
  remove() { this.end.abort(); this.hide(); this.acts.replaceChildren(); this.buttons = []; this.teach.hidden = true; }

  private static get kept() { try { return localStorage.getItem('wild-free-taught') === '1'; } catch { return false; } }
  private never() { this.asked = true; try { localStorage.setItem('wild-free-taught', '1'); } catch { /* it asks again next time */ } }
  private begin() { this.never(); this.learning = true; this.looked = this.free.looked; this.free.chosen = undefined; if (!this.free.touched) this.free.askew(); }
  private stop() { this.learning = false; this.free.shine = this.free.aimAt = undefined; }

  /** Once a picture. Returns where the showing hand is. */
  update(off: boolean, pressed: boolean): Show | undefined {
    if (off) { this.hide(); return; }
    const f = this.free, acts = f.actions;
    if (f.touched && !this.asked) this.asked = true; // whoever begins needs no question
    this.card.hidden = this.asked || this.learning;
    this.teach.hidden = !this.card.hidden;
    const word = this.learning ? '教わるのをやめる' : '教わる'; if (this.teach.textContent !== word) this.teach.textContent = word;
    // The buttons are only made anew when they change, or a press would be lost.
    if (acts.map(a => a.text).join() !== this.buttons.map(b => b.text).join()) {
      this.buttons = acts.map(({ text }) => { const on = document.createElement('button'); on.textContent = text; on.onclick = () => this.free.actions.find(a => a.text === text)?.act(); return { text, on }; });
      this.acts.replaceChildren(...this.buttons.map(b => b.on));
    }
    this.spins.hidden = !f.canSpin;
    const grips = f.grips;
    this.grips.forEach((g, n) => { const at = grips[n]?.at; g.hidden = !at; if (at) g.style.transform = `translate(${at[0] * 1920}px, ${at[1] * 1080}px)`; });
    const b = f.chosen, idle = !!b && !f.busy && !f.holds;
    this.name.hidden = !idle;
    if (b && idle) { const [x, y] = this.onScreen(add(b.rod.at(.5), [0, b.tall, 0])); this.name.textContent = f.name; this.name.style.transform = `translate(${x * 1920}px, ${y * 1080 - 40}px) translate(-50%, -100%)`; }

    const now = performance.now() / 1000, l = this.learning ? this.lesson() : undefined;
    f.shine = l?.body; f.aimAt = l?.aim;
    this.panel.hidden = !l;
    if (this.pulse !== l?.button) { this.pulse?.classList.remove('pulse'); this.pulse = l?.button; this.pulse?.classList.add('pulse'); }
    if (!l) return;
    const text = l.no + l.text;
    if (text !== this.shown) { this.shown = text; this.since = now; this.panel.replaceChildren(Object.assign(document.createElement('small'), { textContent: `焼く台を作る　${l.no} / ${FreeGuide.steps}` }), l.text); }
    if (pressed || f.busy || f.holds) { this.since = now; return; }
    const from = l.button ?? l.from, wait = now - this.since - .6;
    if (!from || wait < 0) return;
    const t = wait / 2.4 % 1, go = clamp01((t - .25) / .5), a = this.place(from), c = l.to ? this.place(l.to) : a, e = go * go * (3 - 2 * go);
    return { x: a.x + (c.x - a.x) * e, y: a.y + (c.y - a.y) * e, press: l.to || l.long ? t > .15 && t < .85 : t > .4 && t < .6, clear: Math.min(1, t * 9, (1 - t) * 9) * .9 };
  }
  private hide() { for (const e of [this.spins, this.name, this.panel, this.card, this.teach, ...this.grips]) e.hidden = true; if (this.buttons.length) { this.acts.replaceChildren(); this.buttons = []; } }
  private place(p: Point): { x: number; y: number } {
    if (Array.isArray(p)) { const [x, y] = this.onScreen(p); return { x: x * 1920, y: y * 1080 }; }
    if (!(p instanceof HTMLElement)) return p;
    let x = p.offsetWidth * .5, y = p.offsetHeight * .62;
    for (let e: HTMLElement | null = p; e && e.id !== 'craft'; e = e.offsetParent as HTMLElement | null) { x += e.offsetLeft; y += e.offsetTop; }
    return { x, y };
  }
  private button(text: string) { return this.buttons.find(b => b.text === text)?.on; }

  // ---- the lesson ----
  private lesson(): FreeLesson | undefined {
    const f = this.free, w = f.world, cook = this.cook.hidden ? undefined : this.cook, game = f.game?.body;
    if (game) {
      const bar = w.bodies.filter(b => b.kind === 'stick').find(b => f.look(b).cradled) ?? w.bodies.find(b => b.kind === 'stick' && !w.lying(b));
      if (!game.string) return { no: 6, text: '肉をつかんで、渡した棒の上へ。離すと吊るせる', from: game.grains[0].x, to: bar?.rod.at(.5), body: game };
      return { no: 7, text: '肉を選んで「火に近づける」で高さを決める。よければ「この台で焼く」', from: f.chosen === game ? undefined : game.grains[0].x, body: game, button: f.chosen === game ? this.button('火に近づける') ?? cook : undefined };
    }
    if (f.looked - this.looked < .30) return { no: 1, text: `何もない所をなぞると、まわりを見渡せる。${matchMedia('(pointer: coarse)').matches ? '2 本の指で広げる' : 'ホイールを回す'}と近づく`, from: { x: 880, y: 350 }, to: { x: 1060, y: 350 } };
    const forks = w.bodies.filter(b => b.kind === 'fork'), bars = w.bodies.filter(b => b.kind === 'stick' && b.long > .74).sort((a, b) => b.long - a.long), laid = w.bodies.find(b => b.kind === 'stick' && f.look(b).cradled);
    if (!laid) {
      const set = (b: FreeBody) => f.look(b).upright && Math.hypot(b.grains[0].x[0], b.grains[0].x[2]) > .20 && Math.hypot(b.grains[0].x[0], b.grains[0].x[2]) < .50;
      const ready = (b: FreeBody) => set(b) && (b.plant?.depth ?? 0) > .06, done = forks.filter(ready);
      if (done.length < 2) {
        const open = forks.filter(b => !ready(b)), rank = (b: FreeBody) => (b === f.chosen ? 1 : 0) + (b.sharp[0] > .5 ? 2 : 0) + (f.look(b).upright ? 4 : 0), b = open.sort((p, q) => rank(q) - rank(p))[0], other = done[0];
        if (!b) return;
        return this.post(b, other, set(b));
      }
      return this.beam(bars.find(b => b === f.chosen) ?? bars[0], forks);
    }
    const under = forks.filter(b => f.look(b).upright);
    if (under.length && !under.some(b => f.ties(b, laid))) {
      const tie = this.button('蔓でくくる');
      return { no: 5, text: tie ? '「蔓でくくる」を押すと、棒が止まる' : '渡した棒に触って選ぶ', from: tie ? undefined : laid.rod.at(.5), body: laid, button: tie };
    }
    return { no: 5, text: 'これで台ができた。「肉を取りに行く」を押して、焼く肉を切ってこよう', button: cook };
  }
  private post(b: FreeBody, other: FreeBody | undefined, set: boolean): FreeLesson {
    const f = this.free, no = other ? 3 : 2, more = other ? '同じように、' : '', mid = b.rod.at(.5), at = f.look(b);
    const x = other ? -Math.sign(other.grains[0].x[0] || 1) * .33 : b.grains[0].x[0] < 0 ? -.33 : .33, aim: Vec = [x, .006, 0], lift: Vec = [x, .22, 0];
    if (b !== f.chosen) return { no, text: other ? 'もう 1 本の、二又の棒に触って選ぶ' : '二又の棒に触って選ぶ', from: mid, body: b };
    const sharp = this.button('先をとがらせる'), up = this.button('立てる'), hit = this.button('石で打ち込む');
    if (b.sharp[0] < .5 && sharp) return { no, text: `${more}「先をとがらせる」を押すと、土に深く刺さる`, body: b, button: sharp };
    if (!at.upright && up) return { no, text: `${more}「立てる」を押す`, body: b, button: up };
    if (!set) return { no, text: `${more}棒をつかんで、火の${x > 0 ? '右' : '左'}の光る輪へ運ぶ`, from: mid, to: lift, body: b, aim };
    return { no, text: `${more}「石で打ち込む」を、しっかり立つまで押す`, body: b, button: hit };
  }
  private beam(b: FreeBody | undefined, forks: FreeBody[]): FreeLesson | undefined {
    if (!b) return;
    const f = this.free, [p, q] = forks.filter(o => f.look(o).upright).map(o => f.cradleOf(o));
    if (!p || !q) return;
    if (b !== f.chosen) return { no: 4, text: '長い棒に触って選ぶ', from: b.rod.at(.5), body: b };
    const a = b.rod.way, c = sub(q, p), side = a[0] * c[2] - a[2] * c[0], on = a[0] * c[0] + a[2] * c[2], off = Math.atan(side / (Math.abs(on) < 1e-6 ? 1e-6 : on)); // the shorter way round
    if (Math.abs(off) > .22 && !this.spins.hidden) return { no: 4, text: '「回す」を押し続けて、2 本の二又に渡せる向きにする', body: b, button: this.spins.querySelectorAll('button')[off > 0 ? 1 : 0], long: true };
    return { no: 4, text: '棒の真ん中をつかんで、2 本の二又の上へ運ぶ', from: b.rod.at(.5), to: blend(p, q, .5), body: b };
  }
}
