// Browser presentation in the same 1920 x 1080 space as C# food picking.
// The only interactive surfaces here are real buttons. Strokes, long presses
// on a lid, picking materials and dragging food stay on the game canvas.
type HudTimer = {
  box: HTMLDivElement; stem: SVGPathElement; state: HTMLElement; time: HTMLElement;
  bar: HTMLElement; marker: HTMLElement;
  x: number; y: number; w: number; h: number; tipX: number; tipY: number;
};

class CookingHud {
  private root = document.getElementById('hud')!;
  private actions = document.getElementById('actions')!;
  private lines = document.getElementById('stems')!;
  private review = document.getElementById('verdict')!;
  private fields = ['live', 'comments', 'hint', 'tag', 'notice', 'dish', 'inside', 'outside', 'verdictWords']
    .map(id => document.getElementById(id)!);
  private timers: HudTimer[] = [];
  private dirty = false;

  private rotation?: RotationBall;
  constructor(private thumb: boolean, private activate: (action: number) => boolean) {
    this.root.classList.toggle('touch', thumb);
    this.actions.addEventListener('contextmenu', e => e.preventDefault());
  }

  private place(node: HTMLElement, x: number, y: number, w: number, h: number) {
    Object.assign(node.style, { left: x + 'px', top: y + 'px', width: w + 'px', height: h + 'px' });
  }

  private swatch(button: HTMLButtonElement, material: number, title: string, reason: string, selected: boolean) {
    // MakeKind from MeatMake.cs. Both dragging and tapping use the game's hit test.
    // The semantic button remains focusable for keyboard activation.
    const image = ['stone', 'slab', 'branch', 'leaf', 'twigs', 'soil'][material];
    button.classList.add('material');
    button.setAttribute('aria-pressed', String(selected));
    const icon = document.createElementNS('http://www.w3.org/2000/svg', 'svg');
    icon.setAttribute('viewBox', '0 0 64 64');
    icon.setAttribute('aria-hidden', 'true');
    const drawing = document.createElementNS('http://www.w3.org/2000/svg', 'use');
    drawing.setAttribute('href', '#art-' + image);
    icon.append(drawing);
    const [name, amount] = title.split('×');
    const label = document.createElement('span'), count = document.createElement('small');
    label.textContent = name.trim();
    count.textContent = reason || (amount ? '×' + amount : '');
    button.append(icon, label, count);
  }

  button(slot: number, action: number, style: number, flags: number, forest: number,
         x: number, y: number, w: number, h: number, title: string, reason: string) {
    // ControlStyle from MeatControls.cs. Flag bits are assigned in WebHud.Controls.
    if (flags & (1 << 17)) {
      const part = (flags >>> 8) & 255;
      const old = this.actions.children[slot];
      if (!this.rotation || this.rotation.part !== part || this.rotation.slot !== slot || old !== this.rotation.node) {
        this.rotation = new RotationBall(slot, part, this.activate);
        if (old) old.replaceWith(this.rotation.node); else this.actions.append(this.rotation.node);
      }
      this.place(this.rotation.node, x, y, w, h);
      this.rotation.update(Number(title));
      return;
    }
    if (flags & (1 << 16)) {
      const dial = document.createElement('label');
      dial.className = 'yaw';
      this.place(dial, x, y, w, h);
      const value = document.createElement('span');
      const slider = document.createElement('input');
      slider.type = 'range';
      slider.min = '0';
      slider.max = '359';
      slider.step = '1';
      slider.value = title;
      slider.setAttribute('aria-label', '回転角度');
      const show = () => {
        value.textContent = slider.value + '°';
        slider.setAttribute('aria-valuetext', value.textContent);
      };
      show();
      slider.oninput = show;
      slider.onpointercancel = () => { slider.value = title; show(); };
      slider.onchange = () => {
        if (dial.isConnected) this.activate(-1000 - 360 * slot - Number(slider.value));
        slider.value = title;
        show();
      };
      dial.append(value, slider);
      const old = this.actions.children[slot];
      if (old) old.replaceWith(dial); else this.actions.append(dial);
      return;
    }
    const kind = ['route', 'primary', 'option', 'knife', 'saw', 'end'][style];
    const tool = kind === 'knife' || kind === 'saw';
    const selected = !!(flags & 1), hold = !!(flags & 2), photo = !!(flags & 4);
    const name = flags & 8 ? '描いた線のまま' : this.thumb && kind === 'saw' ? '弓のこ' : title;
    const button = document.createElement('button');
    button.type = 'button';
    button.className = kind;
    this.place(button, x, y, w, h);
    if (tool) {
      button.classList.add('tool');
      button.setAttribute('aria-pressed', String(selected));
    }
    if (photo && kind === 'end') button.classList.add('primary');
    const material = !!(flags & 128);
    if (material) {
      this.swatch(button, flags >>> 8, title, reason, selected);
    } else {
      const label = document.createElement('span');
      label.textContent = name;
      const large = this.thumb || this.root.classList.contains('creating');
      const base = tool ? (this.thumb ? 40 : 25) :
        kind === 'end' ? 43 : large ? 40 : kind === 'route' ? 30 : reason ? 31 : 39;
      label.style.fontSize = Math.min(base, (w - 12) / name.length) + 'px';
      button.append(label);
    }
    if (!material && (reason || forest)) {
      const note = document.createElement('small');
      const stones = flags & 16 ? '石7' : flags & 64 ? '小石2' : '大石1';
      note.textContent = reason || '森' + String(forest).padStart(2, '0') + '　' +
        (flags & 32 ? '長葉' : '丸葉') + '　' + stones;
      note.style.fontSize = Math.min(this.thumb ? 34 : 27, (w - 10) / note.textContent.length) + 'px';
      button.append(note);
    }
    button.disabled = !!reason;
    if (hold) {
      button.classList.add('hold');
      button.tabIndex = -1;
    } else {
      let cancelled = false;
      button.onpointerdown = e => { cancelled = !e.isPrimary || e.button !== 0; };
      button.onpointercancel = () => { cancelled = true; };
      button.onpointerleave = e => { if (e.buttons) cancelled = true; };
      button.onclick = e => {
        if (!button.isConnected || (e.detail && (cancelled || !this.inside(button, e)))) return;
        if (e.detail) button.blur();
        this.activate(action);
      };
    }
    // Replace on identity changes, even when two cuts have the same caption.
    // The browser then cannot complete a click that started on the old target.
    const old = this.actions.children[slot];
    if (old) old.replaceWith(button);
    else this.actions.append(button);
  }

  private inside(node: HTMLElement, e: MouseEvent) {
    const r = node.getBoundingClientRect();
    return e.clientX >= r.left && e.clientX < r.right && e.clientY >= r.top && e.clientY < r.bottom;
  }

  label(slot: number, text: string, x: number, y: number, value: number) {
    if (slot === 9) {
      this.root.classList.toggle('creating', !!text);
      this.actions.setAttribute('aria-label', text || 'ゲーム操作');
      return;
    }
    const field = this.fields[slot];
    if (field.textContent !== text) field.textContent = text;
    field.hidden = !text;
    if (field.id === 'tag' && text) {
      const creating = this.root.classList.contains('creating');
      const margin = creating ? 350 : 12;
      const size = Math.min(this.thumb ? 38 : 32, (creating ? 1172 : 1800) / Math.max(1, text.length));
      field.style.fontSize = size + 'px';
      const half = 24 + size * text.length / 2;
      field.style.left = Math.min(1920 - margin - half, Math.max(margin + half, x * 1920)) + 'px';
      field.style.top = Math.min(910, Math.max(160, y * 1080 - size - 28)) + 'px';
    }
    if (field.id === 'dish') {
      this.review.hidden = !text;
      document.getElementById('stars')!.textContent = '★'.repeat(value) + '☆'.repeat(5 - value);
    }
    if (field.id === 'outside') {
      const heading = document.getElementById('outsideTitle')!;
      heading.hidden = !text;
      heading.textContent = value ? '肉汁' : '焼き目';
    }
  }

  private newTimer(): HudTimer {
    const box = document.createElement('div'), bar = document.createElement('div');
    const state = document.createElement('span'), time = document.createElement('span');
    const marker = document.createElement('i');
    const stem = document.createElementNS('http://www.w3.org/2000/svg', 'path');
    this.lines.append(stem);
    box.className = 'timer';
    bar.append(marker);
    box.append(state, time, bar);
    this.root.insertBefore(box, this.actions);
    const item = { box, stem, state, time, bar, marker, x: 0, y: 0, w: 0, h: 0, tipX: 0, tipY: 0 };
    this.timers.push(item);
    return item;
  }

  timer(slot: number, x: number, y: number, w: number, h: number, tipX: number, tipY: number,
        selected: boolean, mood: number, at: number, ends: Float32Array, state: string, time: string, font: number) {
    const t = this.timers[slot] ?? this.newTimer();
    if (x !== t.x || y !== t.y || w !== t.w || h !== t.h || tipX !== t.tipX || tipY !== t.tipY) {
      this.place(t.box, x, y, w, h);
      Object.assign(t, { x, y, w, h, tipX, tipY });
      this.dirty = true;
    }
    t.box.classList.toggle('selected', selected);
    t.stem.classList.toggle('selected', selected);
    t.state.style.color = mood === 1 ? '#ffcc73' : mood === 2 ? '#ff866a' : '';
    t.box.style.fontSize = Math.min(font, (w - 20) / Math.max(1, state.length + time.length)) + 'px';
    t.box.style.justifyContent = time ? 'space-between' : 'center';
    if (t.state.textContent !== state) t.state.textContent = state;
    if (t.time.textContent !== time) t.time.textContent = time;
    const colors = ['#b04246', '#d5764d', '#ffc963', '#b38962', '#725341'];
    const parts: string[] = [];
    let start = 0;
    // The float array is borrowed from WASM only for this call.
    ends.forEach((end, i) => {
      const active = at >= start && (at < end || i === ends.length - 1);
      parts.push(colors[i] + (active ? '' : '99') + ' ' + (100 * start) + '% ' + (100 * end) + '%');
      start = end;
    });
    t.bar.style.background = 'linear-gradient(to right,' + parts.join(',') + ')';
    t.marker.style.left = (100 * at) + '%';
  }

  trim(buttons: number, timers: number) {
    while (this.actions.childElementCount > buttons) this.actions.lastElementChild!.remove();
    while (this.timers.length > timers) {
      const t = this.timers.pop()!;
      t.box.remove();
      t.stem.remove();
      this.dirty = true;
    }
  }

  // Route the leaders around other cards once all their positions are known.
  finishFrame() {
    if (!this.dirty) return;
    this.dirty = false;
    for (const t of this.timers) {
      const x = Math.max(t.x + 14, Math.min(t.x + t.w - 14, t.tipX)), y = t.y + t.h;
      let left = Math.min(x, t.tipX), right = Math.max(x, t.tipX);
      let path = 'M' + x + ' ' + y;
      for (const r of this.timers) {
        if (r.y >= t.tipY || r.y + r.h <= y || r.x >= right || r.x + r.w <= left) continue;
        left = Math.min(left, r.x - 5);
        right = Math.max(right, r.x + r.w + 5);
      }
      if (left < Math.min(x, t.tipX) || right > Math.max(x, t.tipX)) {
        const edge = t.tipX - left < right - t.tipX ? left : right;
        path += ' L' + edge + ' ' + (y + 4) + ' V' + (t.tipY - 6);
      }
      t.stem.setAttribute('d', path + ' L' + t.tipX + ' ' + t.tipY);
    }
  }
}
