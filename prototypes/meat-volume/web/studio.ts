// The camera of the player. The game stands still while it goes about; C# draws what stands there from every new place
// (WebMain.Look), so that fire, smoke and whatever a view leaves out are right from there too.
class PhotoStudio {
  private text = '';
  private at: Pose = [0, 0, 1, 0, 0, 0];
  private from: Pose = [0, 0, 1, 0, 0, 0];
  private changed = false;
  private shooting = 0; // 1 once the button was pressed, until the picture shows the last place
  private readonly box: HTMLElement;
  private readonly fingers = new Map<number, [number, number]>();
  private static readonly tall = .2822; // half the height of the picture, one metre away
  /** Nobody takes a picture from under the ground. */
  private static readonly floor = -.15;

  constructor(private readonly canvas: HTMLElement, private readonly print: (text: string) => void) {
    const box = this.box = document.getElementById('studio')!, button = (id: string, act: () => void) => { document.getElementById(id)!.onclick = act; };
    box.querySelector('p')!.textContent = matchMedia('(pointer: coarse)').matches ? '1 本指で回す　2 本指で寄る・ずらす' : 'ドラッグで回す　ホイールで寄る　右ドラッグでずらす';
    button('studioShoot', () => { this.shooting = 1; });
    button('studioBack', () => { this.at = [...this.from]; this.changed = true; });
    button('studioEnd', () => this.close());
    box.addEventListener('pointerdown', e => {
      if (e.target !== box) return;
      try { box.setPointerCapture(e.pointerId); } catch { /* already lifted */ }
      if (this.fingers.size < 2) this.fingers.set(e.pointerId, [e.clientX, e.clientY]);
    });
    box.addEventListener('pointermove', e => {
      const was = this.fingers.get(e.pointerId);
      if (!was || this.shooting) return;
      const now: [number, number] = [e.clientX, e.clientY], dx = now[0] - was[0], dy = now[1] - was[1], other = [...this.fingers].find(([id]) => id !== e.pointerId)?.[1];
      this.fingers.set(e.pointerId, now);
      if (other) { // the middle of the two moves half as far as the one
        this.slide(dx / 2, dy / 2);
        const far = (p: [number, number]) => Math.max(24, Math.hypot(p[0] - other[0], p[1] - other[1]));
        this.nearer(far(was) / far(now), (now[0] + other[0]) / 2, (now[1] + other[1]) / 2);
      } else if (e.buttons & 6 || e.shiftKey) this.slide(dx, dy);
      else this.turn(dx, dy);
    });
    for (const kind of ['pointerup', 'pointercancel', 'lostpointercapture'] as const) box.addEventListener(kind, e => this.fingers.delete(e.pointerId));
    box.addEventListener('wheel', e => { e.preventDefault(); this.nearer(Math.exp(Math.max(-80, Math.min(80, e.deltaY)) * .0018), e.clientX, e.clientY); }, { passive: false });
    box.addEventListener('contextmenu', e => e.preventDefault());
    for (const type of ['keydown', 'keyup'] as const) window.addEventListener(type, e => {
      if (!this.active || !document.getElementById('album')?.hidden) return;
      if (e.key !== 'Tab' && e.key !== 'Enter' && e.key !== ' ') e.stopImmediatePropagation();
      if (type === 'keydown' && e.key === 'Escape') this.close();
    }, { capture: true });
  }

  get active() { return !this.box.hidden; }
  open(text: string, from: Pose) {
    this.text = text; this.from = [...from]; this.at = [...from];
    this.changed = true; this.shooting = 0; this.fingers.clear();
    this.box.hidden = false;
    document.body.classList.add('posing');
  }
  close() {
    this.box.hidden = true; this.fingers.clear(); this.shooting = 0;
    document.body.classList.remove('posing');
  }

  /** Where the eye is now, if the picture does not show that yet. */
  take(always = false): Pose | undefined {
    if (!this.changed && !always) return;
    this.changed = false;
    return [...this.at];
  }
  /** Called when the picture shows the last place. */
  still() {
    if (!this.shooting || this.changed) return;
    this.shooting = 0;
    this.print(this.text);
  }

  private turn(dx: number, dy: number) {
    const a = this.at, k = 3.4 / this.canvas.clientWidth;
    a[0] -= dx * k;
    a[1] += dy * k;
    this.settle();
  }
  /** Towards what lies there, so that one then goes round that too. */
  private nearer(by: number, x: number, y: number) {
    const r = this.canvas.getBoundingClientRect(), was = this.at[2];
    by = Math.max(.16, Math.min(this.most, was * by)) / was;
    this.slide((r.left + r.width / 2 - x) * (1 - by), (r.top + r.height / 2 - y) * (1 - by));
    this.at[2] = was * by;
    this.settle();
  }
  private get most() { return Math.max(3.2, this.from[2] * 1.5); }
  get distance() { return this.at[2]; }
  /** What lies under the finger goes with it. */
  private slide(dx: number, dy: number) {
    const a = this.at, k = 2 * PhotoStudio.tall * a[2] / this.canvas.clientHeight, [sy, cy, sp, cp] = [Math.sin(a[0]), Math.cos(a[0]), Math.sin(a[1]), Math.cos(a[1])];
    const right = [cy, 0, -sy], up = [-sy * sp, cp, -cy * sp];
    for (let n = 0; n < 3; n++) a[3 + n] = Math.max(this.from[3 + n] - 1.6, Math.min(this.from[3 + n] + 1.6, a[3 + n] - right[n] * dx * k + up[n] * dy * k));
    this.settle();
  }
  private settle() {
    const a = this.at;
    a[2] = Math.max(.16, Math.min(this.most, a[2]));
    a[4] = Math.max(PhotoStudio.floor, a[4]);
    a[1] = Math.max(Math.asin(Math.max(-1, Math.min(0, (PhotoStudio.floor - a[4]) / a[2]))), Math.min(1.5, a[1]));
    this.changed = true;
  }
}
