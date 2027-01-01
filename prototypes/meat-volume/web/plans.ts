// A layout contains only terrain and construction in stacking order.
// Keep the existing IndexedDB keys and read WLC1, WLC2 and WLC3.
interface PlanStore {
  readLayout(slot: number): Uint8Array | null;
  writeLayout(slot: number, bytes: Uint8Array): boolean;
}
interface PlanItem { id: number; angle: number; x: number; z: number }
const enum PlanEvent { Close, Open, Example, Slot, Save, Guide, Next }
const enum PlanIO { Read, Write, Example }
const enum PlanResult { Missing = -1, Invalid = -2, Failed = -3, PageOnly = -4 }

const enum PlanFlag { Meat=1, Whole=2, Build=4, Occupied=8, Pit=16, Rack=32, Slab=64 }
class CookingPlans {
  canAdvance(distance: number) {
    return this.step >= 0 && this.step < this.total && distance >= 0 && distance < 116;
  }

  stepTitle(kind: number, frame: number, x: number) {
    if (kind < 0) return '穴を掘る';
    if (kind === MaterialKind.Coal) {
      if (this.guideExample === 3) return (x < 0 ? '左' : x > 0 ? '右' : '中央') + 'に枯れ枝を置く';
      return '枯れ枝を置く';
    }
    if (kind === MaterialKind.Stone) return x < 0 ? '左に石を置く' : '右に石を置く';
    if (kind === MaterialKind.Slab) return '平石を渡す';
    if (frame) return x === 0 ? '竿を渡して結ぶ' : x < 0 ? '左の支柱を用意' : '右の支柱を用意';
    return (x < 0 ? '左' : x > 0 ? '右' : '奥') + 'に長い枝を置く';
  }

  lessonTitle(kind: number, frame: number, x: number) {
    return (this.step + 1) + '/' + this.total + '　' + this.stepTitle(kind,frame,x) + '　光る輪をタップ';
  }

  description(f: PlanFlag, count: number) {
    if (this.slot < 0 && this.example < 0) return '左は見本　右は自分の調理場を保存・呼び出し';
    if (this.confirm) return '保存' + (this.slot + 1) + 'を今の調理場で上書きしますか？';
    if (f & PlanFlag.Meat) return '配置だけ保存できます　入れ替える前に肉を岩へ戻そう';
    switch (this.example) {
      case 0: return '石のかまど　枯れ枝の両側に石を置き、平石を渡す';
      case 1: return '小肉用　岩で肉を選び「枝に吊るす」で固定';
      case 2: return '穴焼き　穴の底に火を起こし、肉を入れて土をかぶせる';
      case 3: return f & PlanFlag.Whole ? '鹿を切らずに火を起こし、胴と脚を竿にくくる' : '丸焼きは鹿を切る前に選んでください';
    }
    if (count < 0) return f & PlanFlag.Occupied ? 'この保存は読み込めません' :
      f & PlanFlag.Build ? '今の配置と穴を保存します　肉と火は含みません' : '素材を置くか、穴を掘ってから保存しよう';
    return '保存' + (this.slot+1) + '　素材' + count + '点' + (f & PlanFlag.Pit ? '・穴あり' : '') + '　火は起こし直します';
  }

  slotTitle(f: PlanFlag, count: number, branches: number) {
    if (count < 0) return f & PlanFlag.Occupied ? '読込不可' : '空き';
    const type = f & PlanFlag.Rack ? '丸焼き' : f & PlanFlag.Pit ? '穴' : f & PlanFlag.Slab ? '平石' : branches >= 3 ? '枝' : '素材';
    return type + '・' + count + '点';
  }

  saveTitle(slot: number, result: number) {
    if (result >= 0) return '保存' + (slot+1) + 'に記録しました　次は「呼び出す」で使えます';
    return result === PlanResult.PageOnly ? '端末に保存できません　このページ内だけで使えます' :
      '保存できません　配置と端末の空き容量を確認してください';
  }

  private static readonly legacy = 0x31434c57;
  private static readonly yawOnly = 0x32434c57; // WLC2, 16-bit orientation
  private static readonly magic = 0x33434c57; // WLC3 adds two 9-bit rotations
  private static readonly cells = 25 * 21;
  private static readonly header = 4 + CookingPlans.cells * 4 + 1;
  private example = -1;
  private slot = -1;
  private confirm = false;
  private step = -1;
  private guideExample = -1;
  private total = 0;
  private open = false;

  close() {
    this.example = this.slot = this.step = -1;
    this.confirm = this.open = false;
    this.guideExample = -1;
    this.total = 0;
  }

  menu(event: PlanEvent, value: number, example: number, out: Int32Array, at: number) {
    let save = false;
    switch (event) {
      case PlanEvent.Close: this.close(); break;
      case PlanEvent.Open: this.close(); this.open = true; break;
      case PlanEvent.Example: this.example = value; break;
      case PlanEvent.Slot: this.slot = value; break;
      case PlanEvent.Save:
        if (this.open && this.slot >= 0) {
          if (value && !this.confirm) this.confirm = true;
          else save = true;
        }
        break;
      case PlanEvent.Guide:
        this.close();
        this.guideExample = example;
        this.total = value;
        this.step = 0;
        break;
      case PlanEvent.Next:
        if (this.step >= 0 && ++this.step >= this.total) this.close();
        break;
    }
    out[at] = +this.open;
    out[at + 1] = this.example;
    out[at + 2] = this.slot;
    out[at + 3] = +this.confirm;
    out[at + 4] = this.step;
    return +save;
  }

  block(meat: boolean, whole: boolean) {
    if (this.example === 3 && !whole) return 2;
    return meat ? 1 : 0;
  }

  private template(index: number, kinds: Uint8Array, rackZ: number, side: number, back: number): PlanItem[] {
    const item = (kind: MaterialKind, n: number, x: number, z: number, angle = 0) => {
      for (let id = 0; id < kinds.length; id++)
        if (kinds[id] === kind && n-- === 0) return { id, angle, x, z };
      throw new Error('Missing construction material');
    };
    const wood = item(MaterialKind.Coal, 0, 0, 0);
    switch (index) {
      case 0: return [wood, item(MaterialKind.Stone, 0, -.13, 0),
        item(MaterialKind.Stone, 1, .13, 0), item(MaterialKind.Slab, 0, 0, 0)];
      case 1: return [wood, item(MaterialKind.Branch, 0, -side, 0, 1),
        item(MaterialKind.Branch, 1, side, 0, 1), item(MaterialKind.Branch, 2, 0, -back)];
      case 2: return [wood]; // DigAt supplies the physical pit profile.
      case 3: return [item(MaterialKind.Coal, 0, -.29, rackZ), item(MaterialKind.Coal, 1, 0, rackZ),
        item(MaterialKind.Coal, 2, .29, rackZ), item(MaterialKind.Branch, 0, -.29, .06, 5),
        item(MaterialKind.Branch, 1, .29, .06, 5), item(MaterialKind.Branch, 2, 0, .1, 4)];
      default: throw new Error('Unknown construction example');
    }
  }

  private valid(earth: Float32Array, steps: PlanItem[], kinds: Uint8Array, rx: number, rz: number) {
    if (earth.length !== CookingPlans.cells || steps.length >= kinds.length) return false;
    let pit = false, frame = 0;
    const used = new Set<number>();
    for (const d of earth) {
      if (!(d >= 0 && d <= Math.fround(.075))) return false;
      if (d > 0) pit = true;
    }
    if (!pit && !steps.length) return false;
    for (const {id, angle, x, z} of steps) {
      const kind = kinds[id];
      if (kind === undefined || kind === MaterialKind.Food || used.has(id)) return false;
      if ((angle & 1023) >= 720 || ((angle >>> 10) & 511) >= 360 || (angle >>> 19) >= 360 || (angle >= 8 && kind === MaterialKind.Soil) ||
          (angle & 7) > (kind === MaterialKind.Branch || kind === MaterialKind.Slab ? 7 : 3)) return false;
      if (!(Math.abs(x) <= rx && Math.abs(z) <= rz) || (kind === MaterialKind.Soil && !pit)) return false;
      if (kind === MaterialKind.Branch && (angle & 4)) frame++;
      used.add(id);
    }
    return frame === 0 || frame === 3;
  }

  private decode(bytes: Uint8Array, earth: Float32Array): PlanItem[] | null {
    const {header} = CookingPlans;
    if (bytes.length < header) return null;
    const file = new DataView(bytes.buffer, bytes.byteOffset, bytes.byteLength);
    const count = file.getUint8(header - 1);
    const version = file.getUint32(0, true);
    const stride = version === CookingPlans.magic ? 13 : version === CookingPlans.yawOnly ? 11 : version === CookingPlans.legacy ? 10 : 0;
    if (!stride || bytes.length !== header + count * stride) return null;
    for (let i = 0; i < earth.length; i++) earth[i] = file.getFloat32(4 + 4*i, true);
    const steps: PlanItem[] = [];
    for (let p = header; p < bytes.length; p += stride) {
      const angle = stride === 13 ? file.getInt32(p+1, true) : stride === 11 ? file.getUint16(p+1, true) : file.getUint8(p+1);
      if ((stride === 10 && angle > 7) || (stride === 11 && angle >= 720)) return null;
      steps.push({id: file.getUint8(p), angle,
        x: file.getFloat32(p+stride-8, true), z: file.getFloat32(p+stride-4, true)});
    }
    return steps;
  }

  private encode(earth: Float32Array, steps: PlanItem[]) {
    const {header} = CookingPlans;
    const file = new DataView(new ArrayBuffer(header + 13 * steps.length));
    file.setUint32(0, CookingPlans.magic, true);
    for (let i = 0; i < earth.length; i++) file.setFloat32(4 + 4*i, earth[i], true);
    file.setUint8(header - 1, steps.length);
    let p = header;
    for (const {id, angle, x, z} of steps) {
      file.setUint8(p, id);
      file.setInt32(p+1, angle, true);
      file.setFloat32(p+5, x, true);
      file.setFloat32(p+9, z, true);
      p += 13;
    }
    return new Uint8Array(file.buffer);
  }

  // The in-memory Placement has four aligned fields. Never keep a view of the
  // WASM heap after the call, including across an asynchronous IndexedDB write.
  exchange(store: PlanStore, op: PlanIO, index: number, earth: Float32Array, items: DataView,
           count: number, kinds: Uint8Array, rx: number, rz: number, rackZ: number, side: number, back: number) {
    if (earth.length !== CookingPlans.cells) return PlanResult.Invalid;
    if (op !== PlanIO.Example && (index < 0 || index >= 3)) return PlanResult.Invalid;
    if (op === PlanIO.Write) {
      const steps: PlanItem[] = [];
      for (let p = 0; p < count * 16; p += 16)
        steps.push({id: items.getInt32(p, true), angle: items.getInt32(p+4, true),
          x: items.getFloat32(p+8, true), z: items.getFloat32(p+12, true)});
      if (!this.valid(earth, steps, kinds, rx, rz) || this.slot !== index) return PlanResult.Invalid;
      try {
        return store.writeLayout(index, this.encode(earth, steps)) ? count : PlanResult.PageOnly;
      } catch { return PlanResult.Failed; }
    }

    let steps: PlanItem[] | null;
    if (op === PlanIO.Read) {
      try {
        const bytes = store.readLayout(index);
        if (!bytes) return PlanResult.Missing;
        steps = this.decode(bytes, earth);
      } catch { return PlanResult.Invalid; }
    } else steps = this.template(index, kinds, rackZ, side, back);
    if (!steps || !this.valid(earth, steps, kinds, rx, rz)) return PlanResult.Invalid;
    let p = 0;
    for (const {id, angle, x, z} of steps) {
      items.setInt32(p, id, true);
      items.setInt32(p+4, angle, true);
      items.setFloat32(p+8, x, true);
      items.setFloat32(p+12, z, true);
      p += 16;
    }
    return steps.length;
  }
}
