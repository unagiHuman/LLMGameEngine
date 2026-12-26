// Fingers, in a browser and on the iPhone: the left part of the screen is a stick that appears under the thumb (pushed past
// its edge: run), the rest turns the view, a button jumps. Nothing is shown before a finger comes, except where there is no mouse.
const REACH = 56;                                       // px from the middle of the stick to its edge
export class TouchControls {
  x = 0; y = 0; run = false;                            // the stick, read each frame as the keys are: y down, length 0..1
  finger = false;                                       // whether the last thing that came down was a finger
  #stick = null; #look = null; #button = null;          // the finger that holds each: {id, x, y}
  constructor(element, {turn, jump, release}) {
    Object.assign(this, {turn, jump, release});
    element.addEventListener('pointerdown', e => { this.finger = e.pointerType === 'touch'; if (this.finger) this.#down(e); });
    element.addEventListener('pointermove', e => { if (e.pointerType === 'touch') this.#move(e); });
    for (const type of ['pointerup', 'pointercancel']) element.addEventListener(type, e => { if (e.pointerType === 'touch') this.#up(e.pointerId); });
    window.addEventListener('blur', () => { for (const held of [this.#stick, this.#look, this.#button]) if (held) this.#up(held.id); });
    if (globalThis.matchMedia?.('(pointer: coarse)').matches) this.#show();
  }
  #show() {
    if (this.ring) return;
    const round = (size, style, text = '') => {
      const e = document.createElement('div');
      e.style.cssText = `position: fixed; width: ${size}px; height: ${size}px; box-sizing: border-box; border-radius: 50%; pointer-events: none; ${style}`;
      e.textContent = text;
      return document.body.appendChild(e);
    };
    const edge = 'border: 2px solid rgba(255, 255, 255, 0.7);';
    this.ring = round(REACH * 2, edge + 'background: rgba(36, 49, 58, 0.2);');
    this.knob = round(52, 'background: rgba(255, 255, 255, 0.7);');
    this.jumpButton = round(84, edge + 'right: 26px; bottom: 30px; background: rgba(36, 49, 58, 0.3); color: white; font: 600 16px sans-serif; line-height: 80px; text-align: center; user-select: none;', 'Jump');
    const info = document.getElementById('info');
    if (info) info.textContent = 'Left thumb: move (push far: run). Right: look around.';
    this.draw();
  }
  // At rest the stick waits at the lower left; held, it is where the thumb came down. Also after a resize.
  draw() {
    if (!this.ring) return;
    const {x, y} = this.#stick ?? {x: 96, y: window.innerHeight - 104};
    const put = (e, x, y) => { e.style.left = `${x}px`; e.style.top = `${y}px`; e.style.opacity = this.#stick ? 1 : 0.5; };
    put(this.ring, x - REACH, y - REACH);
    put(this.knob, x + this.x * REACH - 26, y + this.y * REACH - 26);
    this.jumpButton.style.opacity = this.#button ? 1 : 0.8;
  }
  #down(e) {
    this.#show();
    const held = {id: e.pointerId, x: e.clientX, y: e.clientY};
    const toJump = Math.hypot(held.x - (window.innerWidth - 68), held.y - (window.innerHeight - 72));
    if (toJump < 56 && !this.#button) { this.#button = held; this.jump(); }
    else if (held.x < window.innerWidth * 0.45 && !this.#stick) this.#stick = held;
    else this.#look ??= held;
    this.draw();
  }
  #move(e) {
    if (e.pointerId === this.#stick?.id) {
      const x = e.clientX - this.#stick.x, y = e.clientY - this.#stick.y, far = Math.hypot(x, y);
      const use = far && Math.min(1, Math.max(0, (far / REACH - 0.15) / 0.85)) / far;   // nothing in the middle 15%
      this.x = x * use; this.y = y * use; this.run = far > REACH * 1.15;
      this.draw();
    } else if (e.pointerId === this.#look?.id) {
      this.turn((e.clientX - this.#look.x) * 0.006, (e.clientY - this.#look.y) * 0.006);
      this.#look.x = e.clientX; this.#look.y = e.clientY;
    }
  }
  #up(id) {
    if (id === this.#stick?.id) { this.#stick = null; this.x = this.y = 0; this.run = false; }
    if (id === this.#look?.id) this.#look = null;
    if (id === this.#button?.id) { this.#button = null; this.release(); }
    this.draw();
  }
}
