// This side owns the WASM heap, the TS rules and the save filesystem. It
// records ordered presentation changes without touching a browser surface.
type SimulationApi = typeof import('./engine/simulation.mjs');
type Arena = InstanceType<SimulationApi['TransferArena']>;
type BootGame = { module: WebAssembly.Module; options: number; font: number; ahead: AheadPiece[] };
type InputEventData =
  | ['pointer', Parameters<SendPointer>]
  | ['key', Parameters<SendKey>]
  | ['wheel', Parameters<SendWheel>]
  | ['command', number, number];
type StepGame = {
  events: InputEventData[];
  font: number;
  audio: number;
  renew: boolean;
  recycle?: ArrayBuffer;
  inputAt?: number;
  /** Draw once from here instead of a step of the game, see studio.ts. */
  pose?: Pose;
};
type Calls<T, K extends keyof T> = {
  [P in K]: T[P] extends (...args: infer A) => unknown ? [P, A] : never
}[K];
type Change =
  | Calls<MeatPage, 'program' | 'material' | 'texture' | 'text' | 'freeTexture' | 'freeMesh' | 'upload' | 'present' | 'photo' | 'craftState'>
  | Calls<CookingHud, 'button' | 'timer' | 'label' | 'trim'>
  | ['stage', Parameters<BrowserInput['stage']>]
  | ['album', []]
  | ['note', [string]];
type GamePacket = {
  changes: Change[];
  end: number;
  pcm?: Int16Array;
  recycle?: ArrayBuffer;
  memory: number;
  bytes: number;
  workerMs: number;
  inputAt?: number;
  /** A lump of food is in the hand. */
  holds: boolean;
};
interface WorkerStore extends PlanStore {
  open(): Promise<void>;
  files(fs: unknown, folder: string): void;
  look(): void;
  picture(): void;
}

class SimulationWorker {
  private changes: Change[] = [];
  private arena!: Arena;
  private id = 0;
  private slots: number[] = [];
  private stage = 0;
  private frame!: () => number;
  private pointer!: SendPointer;
  private key!: SendKey;
  private wheel!: SendWheel;
  private renew!: () => void;
  private command!: SendCommand;
  private hear!: Hear;
  private pose!: SendPose;
  private memory!: () => number; // supplied by web_run
  private notices: string[] = [];

  constructor(readonly store: WorkerStore, private api: SimulationApi) {}

  readonly host = {
    ...new MeatRules(),
    options: 0,
    ui: { cardFont: 38 },
    input: {
      stage: (multi: boolean, outside: boolean) => {
        this.stage = this.id;
        this.changes.push(['stage', [multi, outside]]);
      },
    },
    hud: {
      button: (...args: Parameters<CookingHud['button']>) => {
        this.slots[args[0]] = this.id;
        this.changes.push(['button', args]);
      },
      label: (...args: Parameters<CookingHud['label']>) => this.changes.push(['label', args]),
      timer: (...args: Parameters<CookingHud['timer']>) => {
        args[10] = this.arena.copy(args[10]);
        this.changes.push(['timer', args]);
      },
      trim: (buttons: number, timers: number) => {
        this.slots.length = buttons;
        this.changes.push(['trim', [buttons, timers]]);
      },
    },
    run: (_page: unknown, frame: () => number, pointer: SendPointer, key: SendKey, wheel: SendWheel,
          renew: () => void, command: SendCommand, hear: Hear, pose: SendPose) => {
      Object.assign(this, {frame, pointer, key, wheel, renew, command, hear, pose});
    },
  };
  files(fs: unknown, folder: string) { this.store.files(fs, folder); }
  note(text: string) { this.notices.push(text); }
  ahead = new AheadPieces();
  readonly album = { all: () => this.changes.push(['album', []]) };
  craftState(...args: Parameters<MeatPage['craftState']>) { this.changes.push(['craftState', args]); }
  photo(...args: Parameters<MeatPage['photo']>) { this.changes.push(['photo', args]); }
  program(...args: Parameters<MeatPage['program']>) { this.changes.push(['program', args]); }
  material(...args: Parameters<MeatPage['material']>) { this.changes.push(['material', args]); }
  text(...args: Parameters<MeatPage['text']>) { this.changes.push(['text', args]); }
  freeTexture(id: number) { this.changes.push(['freeTexture', [id]]); }
  freeMesh(id: number) { this.changes.push(['freeMesh', [id]]); }
  texture(...args: Parameters<MeatPage['texture']>) {
    args[3] = this.arena.copy(args[3]);
    this.changes.push(['texture', args]);
  }
  mesh(heap: Uint8Array, slot: number, vertices: number, count: number, capacity: number,
       indices: number, many: number, colors: number, tinted: number, guides: number, length: number) {
    const m = meshViews(heap, vertices, count, capacity, indices, many, colors, tinted, guides, length);
    m.vertices = this.arena.copy(m.vertices);
    if (m.indices) m.indices = this.arena.copy(m.indices);
    if (m.guides) m.guides = this.arena.copy(m.guides);
    if (m.colors) m.colors = this.arena.copy(m.colors);
    this.changes.push(['upload', [slot, m]]);
  }
  draw(_heap: Uint8Array, ...args: Parameters<typeof frameViews>) {
    const f = frameViews(...args);
    this.changes.push(['present', [{
      view: this.arena.copy(f.view), lights: this.arena.copy(f.lights),
      transforms: this.arena.copy(f.transforms), corners: this.arena.copy(f.corners),
      overlays: this.arena.copy(f.overlays),
    }]]);
  }

  async boot(initial: BootGame, create: (config: object) => Promise<unknown>) {
    this.arena = new this.api.TransferArena();
    this.host.options = initial.options;
    this.host.ui.cardFont = initial.font;
    this.ahead = new AheadPieces(initial.ahead);
    await this.store.open();
    await this.load(initial.module, create);
    if (!this.frame) throw Error('ゲームが始まりませんでした');
    return this.finish(2, 0);
  }

  /** The program as a helper of the start: no game, only its share. */
  async help(request: AheadRequest, create: (config: object) => Promise<unknown>) {
    this.host.options = request.options;
    this.ahead = new AheadPieces([], request.share);
    await this.load(request.module, create);
    return this.ahead.all();
  }

  private load(module: WebAssembly.Module, create: (config: object) => Promise<unknown>) {
    return create({
      page: this,
      instantiateWasm: (imports: WebAssembly.Imports, done: (instance: WebAssembly.Instance) => void) => {
        const instance = new WebAssembly.Instance(module, imports);
        done(instance);
        return instance.exports;
      },
    });
  }

  step(id: number, input: StepGame) {
    const start = performance.now();
    this.id = id;
    this.arena = new this.api.TransferArena(input.recycle);
    this.host.ui.cardFont = input.font;
    if (input.renew) this.renew();
    if (input.pose) { this.pose(...input.pose); return this.finish(0, performance.now() - start); }
    for (const event of input.events) {
      switch (event[0]) {
        case 'pointer': this.pointer(...event[1]); break;
        case 'key': this.key(...event[1]); break;
        case 'wheel': this.wheel(...event[1]); break;
        case 'command': {
          const [, action, shown] = event;
          // Negative handles name a displayed slot. A later occupant of
          // that slot must never receive a click on the previous button.
          if (action === -1 || (shown >= this.stage &&
              (action > 0 || this.slots[-2 - displayedHandle(action)] <= shown))) this.command(action);
          break;
        }
      }
    }
    this.store.picture();
    const end = this.frame();
    if (end < 0) throw Error('ゲームが止まりました');
    let pcm: Int16Array | undefined;
    if (end !== 2 && input.audio) {
      const samples = this.hear(Math.abs(input.audio));
      if (input.audio > 0) pcm = samples;
    }
    return this.finish(end, performance.now() - start, input.inputAt, pcm);
  }

  private finish(end: number, workerMs: number, inputAt?: number, pcm?: Int16Array) {
    for (const text of this.notices) this.changes.push(['note', [text]]);
    this.notices.length = 0;
    const {changes, arena} = this;
    const value: GamePacket = {changes, end, workerMs, inputAt, pcm, memory: this.memory(), holds: this.host.session.interaction.touching,
      recycle: arena.reusable(), bytes: arena.bytes + (pcm?.byteLength ?? 0)};
    this.changes = [];
    const transfer: Transferable[] = arena.buffers;
    if (pcm) transfer.push(pcm.buffer as ArrayBuffer);
    return {value, transfer};
  }
}
