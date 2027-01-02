// A finger hides what it holds. While something is in it, a round glass above the finger shows what lies below.
/** Where to look, 0..1 across and down the picture; true: under the finger itself. */
type LoupeSpot = true | [number, number] | undefined;

class FingerLoupe {
  private finger?: { id: number; x: number; y: number };
  private readonly glass = document.getElementById('loupe') as HTMLCanvasElement;
  private readonly pen = this.glass.getContext('2d')!;
  private side = 0; // above the finger, or beside it where there is no room above

  constructor(private readonly canvas: HTMLCanvasElement) {
    canvas.addEventListener('pointerdown', e => { if (e.pointerType === 'touch' && !this.finger) this.finger = { id: e.pointerId, x: e.clientX, y: e.clientY }; });
    window.addEventListener('pointermove', e => { if (this.finger?.id === e.pointerId) { this.finger.x = e.clientX; this.finger.y = e.clientY; } });
    for (const kind of ['pointerup', 'pointercancel'] as const) window.addEventListener(kind, e => { if (this.finger?.id === e.pointerId) this.finger = undefined; });
  }

  /** Right after the picture was drawn, while it can still be read. */
  update(spot: LoupeSpot) {
    const f = this.finger, g = this.glass, show = !!f && !!spot;
    if (g.hidden === show) g.hidden = !show;
    if (!f || !spot) { this.side = 0; return; }
    const c = this.canvas, r = c.getBoundingClientRect(), wide = Math.round(Math.min(132, r.height * .34)), sharp = Math.min(2, devicePixelRatio), px = Math.round(wide * sharp);
    if (g.width !== px) { g.width = g.height = px; g.style.width = g.style.height = wide + 'px'; }
    const x = spot === true ? f.x : r.left + spot[0] * r.width, y = spot === true ? f.y : r.top + spot[1] * r.height;
    // Above, unless that leaves the window; it does not jump back and forth at the edge.
    const above = Math.min(f.y, y) - 46 - wide;
    if (above < (this.side ? 24 : 4)) this.side ||= f.x > innerWidth / 2 ? -1 : 1; else this.side = 0;
    const left = this.side ? f.x + this.side * (wide / 2 + 64) : f.x, top = this.side ? Math.max(4, Math.min(innerHeight - wide - 4, f.y - wide / 2 - 30)) : above;
    g.style.transform = `translate(${Math.max(4, Math.min(innerWidth - wide - 4, left - wide / 2))}px, ${top}px)`;
    const k = c.width / r.width, cut = wide / 1.7 * k;
    this.pen.fillStyle = '#0b0806';
    this.pen.fillRect(0, 0, px, px);
    this.pen.drawImage(c, (x - r.left) * k - cut / 2, (y - r.top) * k - cut / 2, cut, cut, 0, 0, px, px);
    this.pen.strokeStyle = '#ffe2a0'; this.pen.lineWidth = 1.6 * sharp;
    this.pen.beginPath(); this.pen.arc(px / 2, px / 2, 7 * sharp, 0, 7); this.pen.stroke();
  }
}
