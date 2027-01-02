// Browser presentation in the same 1920 x 1080 space as C# food picking.
// The only interactive surfaces here are real buttons. Strokes, long presses
// on a lid, picking materials and dragging food stay on the game canvas.
type HudTimer = {
  box: HTMLDivElement; stem: SVGPathElement; state: HTMLElement; time: HTMLElement;
  bar: HTMLElement; marker: HTMLElement;
  x: number; y: number; w: number; h: number; tipX: number; tipY: number;
};

const hudTitles: Readonly<Record<string, string>> = {
  '@Binding': '鹿の胴と脚を竿にくくっています', '@Turning': '回転中　鹿をタップして岩か皿へ',
  '@Live': '配信中', '@Workshop': '調理場づくり',
  '@MakePhoto': '作った所も写す', '@Resume': 'この鹿を続ける',
  '@Review': '評価を見る', '@CloseReview': '評価を閉じる', '@DishPhoto': '写真を撮る',
  '@SameForest': '同じ森でもう一頭', '@OtherForest': '別の森へ', '@Album': 'アルバム',
  '@Restart': 'もう一度さばく', '@Photo': '写真', '@Knife': '包丁', '@Saw': 'のこぎり',
  '@Lay': '包丁を置く', '@RoastView': '竿を見る', '@Finish': 'これで完成', '@Continue': 'まだ続ける',
  '@Rock': '岩に戻す', '@Pole': '竿で焼く', '@Net': '網で焼く'
};

const rotationText = {
  help: '回転球　左右で水平、上下で傾き、外周でひねり',
  yaw: '水平', pitch: '上下', roll: 'ひねり'
};

// Matches MeatMake.PlacementMiss. The solver reports the failed constraint.
const enum PlacementMiss { None, General, Boundary, Roof, Height, Hanging }
function editorCaption(code: EditorAdvice, name: string, x: number, y: number, twist: number) {
  switch (code) {
    case EditorAdvice.TripodMissing: return '広場の中央をタップして吊り位置に戻す';
    case EditorAdvice.TripodSeat: return '火から離して固定します　「枝に吊るす」で決定';
    case EditorAdvice.GapSeat: return '隙間に置きます　「ここに置く」で決定';
    case EditorAdvice.Blocked: return '置けません　枠の中をタップするか回転';
    case EditorAdvice.Seat: return '緑は焼く部分　タップで位置を調整';
    case EditorAdvice.Rub: return x === 100 ? '指を離して着火' : '左右にこすって火を起こす　' + x + '%';
    case EditorAdvice.Dig: return '土をなぞって掘る　掘った土は左下の「土」から';
    case EditorAdvice.OpenLeaf: return '離して葉を開く';
    case EditorAdvice.Small: return '包むには肉を小さく切り分けよう';
    case EditorAdvice.Outside: return '枠の中へ移動　枠の外で離すとキャンセル';
    case EditorAdvice.Wrap: return '離して肉を葉で包む';
    case EditorAdvice.Gap: return '離すと隙間に入る';
    case EditorAdvice.Stack: return '離して上に重ねる';
    case EditorAdvice.Place: return 'ここで離して置く';
    case EditorAdvice.Miss:
      switch (x) {
        case PlacementMiss.Boundary: return '枠からはみ出します　中央へ移動しよう';
        case PlacementMiss.Roof: return '上の素材にぶつかります';
        case PlacementMiss.Height: return '高さの上限を超えます';
        case PlacementMiss.Hanging: return '吊るした肉にぶつかります';
        default: return 'ここには置けません　枠の内側でもう一度';
      }
    case EditorAdvice.Hidden: return '平石　隠れた素材の位置をもう一度タップで選択';
    case EditorAdvice.Under: return name + '　隙間に配置　上に置くなら「上に移す」';
    case EditorAdvice.Spatial: return name + '　水平 ' + x + '°　上下 ' + y + '°　ひねり ' + twist + '°';
    case EditorAdvice.Move: return name + '　中心から X ' + x + ' / Z ' + y + ' mm　矢印で移動';
    case EditorAdvice.Details: return name + '　軸を選んで＋−で回転';
    case EditorAdvice.Rotate: return name + '　' + x + '°　左右で水平・上下で傾き';
    case EditorAdvice.Coal: return '火を起こしたい場所をタップ';
    case EditorAdvice.Stone: return '火の両側に置く　石の上をタップで積む';
    case EditorAdvice.Slab: return '平石を置いて、天板にするか壁に立てよう';
    case EditorAdvice.Branch: return '地面をタップ　吊るし焼きには長い枝が3本';
    case EditorAdvice.Leaf: return '肉をタップして包む　土に置いて敷く';
    case EditorAdvice.Spread: return '葉を敷く場所をタップ　包むときは吸着入';
    case EditorAdvice.Soil: return '土をかぶせたい場所をタップ';
    default: throw Error('Unknown editor advice ' + code);
  }
}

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

  /** Whether the yard first needs a fire made by hand, see craft.ts. */
  static fireFirst?: () => boolean;

  button(slot: number, action: number, style: number, flags: number, forest: number,
         x: number, y: number, w: number, h: number, title: string, reason: string) {
    if (title.startsWith("@")) title = hudTitles[title] ?? cookingTitles[title] ?? title;
    if (title === '調理場を作る' && CookingHud.fireFirst?.()) title = '火を起こす';
    if (reason.startsWith("@")) reason = cookingTitles[reason] ?? reason;
    // ControlStyle from MeatControls.cs. Flag bits are assigned in WebHud.Controls.
    if (flags & (1 << 17)) {
      const part = (flags >>> 8) & 255;
      const old = this.actions.children[slot];
      if (!this.rotation || this.rotation.part !== part || this.rotation.slot !== slot || old !== this.rotation.node) {
        this.rotation = new RotationBall(slot, part, this.activate);
        if (old) old.replaceWith(this.rotation.node); else this.actions.append(this.rotation.node);
      }
      this.place(this.rotation.node, x, y, w, h);
      this.rotation.update(Number(title), flags >>> 18);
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
      note.textContent = reason || craftWoods[forest - 1]?.name || '';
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
    if (slot === 2 && value) text = editorCaption(value & 255, text, x, y, value >> 8);
    if (slot === 0 || slot === 2 || slot === 9) text = hudTitles[text] ?? text;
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

// Keys correspond to CookingAction names. The native picker only needs the
// action, rectangle, subject and presence of a disabled reason.
const cookingTitles: Readonly<Record<string,string>> = {
  '@Visit':'作る場所へ', '@Clearing':'調理場を作る', '@Side':'横から', '@Overhead':'上から',
  '@Dig':'掘る', '@StopDig':'やめる', '@Undo':'ひとつ戻す', '@Clear':'ぜんぶ片づける',
  '@Rotate':'向きを変える', '@Return':'戻す', '@Replace':'取りかえる', '@Open':'葉を開く',
  '@Peek':'のぞく', '@Hang':'枝で吊るす', '@Raise':'高くする', '@Lower':'低くする', '@Untie':'下ろす',
  '@DigPit':'穴を掘る', '@Uncover':'掘り出す', '@StopDigPit':'やめる', '@StopUncover':'やめる',
  '@ReturnLeaf':'葉を戻す', '@ReturnWrap':'包みを戻す', '@TurnLeaf':'向きを変える', '@ToRock':'岩に戻す',
  '@Spin':'回し続ける', '@StopSpin':'止める', '@Fast':'早送り', '@Normal':'通常速度',
  '@Kindle':'火を起こす', '@StopKindle':'やめる', '@TooWide':'穴から出る大きさ',
  '@Full':'空きがない', '@Large':'大きすぎる'
};

function cookingCaption(op: CookCaption, f: number, bits: number, n: number, a: number, b: number, c: number) {
  const ready = bits & CookFlag.Ready, over = bits & CookFlag.Over, rare = bits & CookFlag.Rare;
  const scorched = bits & CookFlag.Scorched, dark = bits & CookFlag.Dark, black = bits & CookFlag.Black;
  const shaft = f & TimerFact.Shaft, hot = f & TimerFact.Hot, fire = f & TimerFact.Fire;
  switch (op) {
    case CookCaption.Hearth: {
      let mood = !ready ? 0 : over ? 2 : 1;
      let state = !(f & TimerFact.Sample) ? '計測中' : !rare ? '生' : !ready ? 'レア' :
        !(bits & CookFlag.Late) ? '食べごろ' : !over ? 'よく焼けた' : '焼きすぎ';
      if (!shaft && bits & CookFlag.Turn && !mood) state = '裏返しどき';
      if (black || dark) { mood=2; state=black ? '焦げてきた' : '焦げそう'; }
      let time = '';
      if (a >= 0) {
        const s = a > 10 ? Math.round(a/5)*5 : Math.max(1,Math.ceil(a));
        time = (f & TimerFact.Brief ? '' : 'あと') + (s >= 60 ? Math.ceil(s/60)+'分' : s+'秒');
      }
      if ((f & TimerFact.Rack) && (f & TimerFact.Sample)) {
        if (!fire) { mood=0; state='火なし'; time='再点火'; }
        else if (!mood) {
          state = rare ? 'レア' : '丸焼き中';
          time = a >= 0 ? 'あと約'+Math.ceil(a)+'秒' : '経過'+Math.trunc(b)+'秒';
        }
      }
      if (mood===2) time = dark && !black && !ready ? shaft ? '回して' : '裏返して' : '';
      return {state:(n ? n+'枚　' : '')+state, time, mood};
    }
    case CookCaption.Yard: {
      const state = scorched ? '焦げ' : over ? '焼きすぎ' : ready ? '食べごろ' : !hot ? '生' :
        bits & CookFlag.Turn ? '裏返しどき' : rare ? 'レア' : c > Math.fround(.4) ? '蒸し焼き中' : '加熱中';
      const method = f & TimerFact.Wrap ? '葉包み' : f & TimerFact.Hanging ? '吊るし' :
        !fire && hot ? '余熱' : f & TimerFact.Head ? '頭' : '鹿肉';
      const elapsed = Math.trunc(b);
      const time = !hot ? fire ? '火が遠い' : '火なし' : a>0 && !ready && !scorched ?
        'あと約'+Math.ceil(a)+'秒' : '経過'+Math.trunc(elapsed/60)+':'+String(elapsed%60).padStart(2,'0');
      return {state:method+'・'+state,time,mood:over || scorched ? 2 : ready ? 1 : 0};
    }
    case CookCaption.Readout: {
      const method = n>0 ? n===1 ? '吊るし・低　' : '吊るし・高　' : f & TimerFact.Wrap ? '葉包み　' : f & TimerFact.Inside ? '囲いの中　' : '';
      const heat = a<Math.fround(.035) ? fire ? '火が遠い' : '火なし' : b>Math.fround(.4) ? '蒸し焼き' :
        c>Math.fround(.47) ? '熱がこもる' : a>Math.fround(.7) ? '強火' : '弱火';
      return method+heat+'　'+(scorched ? '焦げ' : !(bits & CookFlag.Warming) ? '生' :
        !ready ? '火が通りかけ' : !over ? 'そろそろ' : 'よく火が通った');
    }
    case CookCaption.Oven:
      if ((f & OvenFact.Blocked) && (f & OvenFact.Dug) && (f & OvenFact.HasStone) && !(f & OvenFact.Lined)) return '「まだ続ける」で葉を敷く';
      if (f & OvenFact.Highlight) return f & OvenFact.Covered ? '土を横に払う' : '光る土をなぞる';
      if (f & OvenFact.Covered) return !(f & OvenFact.Hot) ? '石が冷めた' : f & OvenFact.Ready ? 'そろそろ' : '蒸している';
      if (f & OvenFact.Cleared) return '葉の端を引いて開く';
      if (f & OvenFact.Wrapped) return '土の山を包みへ引く';
      if (f & OvenFact.OnLeaf) return f & OvenFact.Opened ? '肉を押して取り出す' : '葉の端を反対側へ引く';
      if (f & OvenFact.Lined) return '岩の肉を選んで葉で包む';
      if (f & OvenFact.HoldingStone) return '火で焼く　穴に置く';
      if ((f & OvenFact.CoalA && a<Math.fround(.99)) || (f & OvenFact.CoalB && b<Math.fround(.99))) return '石を焼いている';
      return f & OvenFact.HasStone ? '葉を穴に敷く' : f & OvenFact.Dug ? '石を穴へ引く' : '石を火へ引く';
    case CookCaption.Notice:
      return (shaft ? '竿の肉　' : '網の肉　')+(n===3 ? '焦げそう' : n===2 ? '食べごろ' : shaft ? '回しどき' : '裏返しどき');
    case CookCaption.Stop:
      return ['','裏返しどき','竿を回すころ','食べごろ','もうすぐ焦げる'][n];
  }
}
