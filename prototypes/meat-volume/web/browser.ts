// Browser scheduling. The game owns the stage, simulation, cooking speed
// and UI hit targets. The page provides the canvas and frame counters.
type Hear = (frames: number) => Int16Array;
type Pose = [yaw: number, pitch: number, distance: number, x: number, y: number, z: number];
type SendPose = (...pose: Pose) => void;
interface BrowserPage {
  canvas: HTMLCanvasElement;
  gone?: boolean;
  album: { readonly open: boolean };
  store: { picture(): void };
  sound: { picture(hear: Hear): void };
  stopped(error: unknown): void;
  first(): void;
  renew?: () => void;
  resume?: () => void;
  round?: FrameRequestCallback;
  keep?: boolean;
  times: number[][];
  making?: number[];
  sent: number;
  drawn: number;
  heard: number;
  pictures: number;
  stats?: RenderStats;
  memory?: () => number;
  craft?: CraftYard;
  studio: PhotoStudio;
  holds: boolean;
}

class MeatRules {
  readonly loop = new GameLoop();
  readonly session = new GameSession();
  readonly camera = new GameCamera(this.session);
  readonly yard = new CookingYard();
  readonly plans = new CookingPlans();
  readonly guide = new CookingGuide(this.yard, this.plans);
  readonly cooking = new CookingRules();
  readonly deer = new DeerRules();
  readonly display = new CookingDisplay();
  readonly play = new PlayFlow(this.session, this.cooking);
  readonly score = scoreDish;
}

class MeatBrowser {
  readonly input = new BrowserInput();
  session?: GameSession; // without a worker, see page.html
  progress?: BrowserProgress;
  readonly hud: CookingHud;
  readonly options: number;
  readonly woods: number;
  private waiting = false;

  constructor(readonly canvas: HTMLCanvasElement, readonly ui: BrowserUi) {
    const asked = new URLSearchParams(location.search);
    const thumb = matchMedia('(pointer: coarse)').matches || asked.get('thumb') === '1';
    this.hud = new CookingHud(thumb, action => this.progress?.activate(action) ?? false);
    // The page draws by this number, so the draw is made here.
    const woods = this.woods = Math.min(4, Math.max(0, Number(asked.get('woods')) | 0)) || 1 + Math.floor(4 * Math.random());
    // WebMain.Start reads touch layout, forest 1..4 and the construction area.
    this.options = Number(thumb) | (woods << 1) | (asked.get('make') === '0' ? 0 : 16) | (asked.get('ahead') === 'check' ? 32 : 0);
    const most = Number(asked.get('rows')) || (thumb ? 720 : 1080);
    ui.fit(canvas, most, thumb);
    for (const kind of ['touchmove', 'gesturestart', 'gesturechange', 'dblclick']) {
      document.addEventListener(kind, e => {
        if (!(e.target instanceof Element && e.target.closest('#album'))) e.preventDefault();
      }, { passive: false });
    }
  }

  // Called once by web_run. A new stage resets input without adding listeners.
  run(page: BrowserPage, frame: () => -1 | 0 | 1 | 2, pointer: SendPointer,
      key: SendKey, wheel: SendWheel, renew: () => void, command: SendCommand, hear: Hear, pose: SendPose) {
    page.renew = renew;
    let ready = false;
    const blocked = () => !!page.gone || page.album.open || page.studio.active || !!page.craft?.active;
    const progress = this.progress = new BrowserProgress(request => {
      if (request > 0 && page.craft?.takes(request)) return 1;
      if (request !== 0 && request !== -1) page.stats?.command(request);
      return command(request);
    },
      () => !ready || blocked() || document.hidden || this.input.pointing);
    progress.shortcuts();
    const cancel = this.input.attach(this.canvas, blocked, (...args) => {
      page.stats?.point(args[1]);
      pointer(...args);
    }, key, wheel, () => progress.cancel());
    if (page.craft) {
      page.craft.settle(this.woods);
      page.craft.cancel = cancel;
      page.craft.send = command;
      this.input.onStage = () => page.craft!.again();
    }
    page.times = [];
    let before = 0, paused = false;
    const round = (now: number) => {
      if (page.gone) { this.waiting = true; return; }
      if (page.album.open) {
        if (!paused) cancel();
        paused = true;
        before = now;
        requestAnimationFrame(round);
        return;
      }
      if (page.studio.active) {
        if (!paused) cancel();
        paused = true;
        before = now;
        const at = page.studio.take(true)!;
        pose(...at);
        page.studio.still();
        requestAnimationFrame(round);
        return;
      }
      paused = false;
      page.holds = this.session?.interaction.touching ?? false;
      page.store.picture();
      const from = performance.now();
      try {
        const inputAt = page.stats?.takeInput();
        const end = frame();
        ready = end === 0;
        this.hud.finishFrame();
        page.stats?.applied(inputAt);
        if (end === 2) { // C# is preparing the sounds before the first picture.
          (page.making ??= []).push(performance.now() - from);
          requestAnimationFrame(round);
          return;
        }
        if (end < 0) { page.stopped(Error('ゲームが止まりました')); return; }
        const started = performance.now();
        page.sound.picture(hear);
        page.heard = performance.now() - started;
      } catch (e) {
        ready = false;
        page.stopped(e);
        throw e;
      }
      page.stats?.record(now - before, performance.now() - from, page);
      if (page.keep) page.times.push([now - before, performance.now() - from, page.sent, page.drawn, page.heard]);
      before = now;
      page.sent = 0;
      if (page.pictures === 1) page.first();
      requestAnimationFrame(round);
    };
    page.round = round;
    page.resume = () => {
      if (this.waiting && !page.gone) {
        this.waiting = false;
        requestAnimationFrame(round);
      }
    };
    requestAnimationFrame(round);
  }
}
