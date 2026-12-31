// Browser presentation only. This object never advances the game or dispatches actions.
class BrowserUi {
  private readonly hud = document.getElementById('hud')!;
  private readonly say = document.getElementById('say')!;
  private readonly step = document.getElementById('step')!;
  private readonly bar = document.querySelector<HTMLElement>('#bar i')!;
  private readonly toast = document.getElementById('note')!;
  private readonly total: number;
  private loaded = 0;
  private hideNote?: number;
  private retry?: number;
  private failed = false;
  cardFont = 38;

  constructor(sizes: Record<string, number>) {
    this.total = Object.values(sizes).reduce((a, b) => a + b, 0);
  }

  progress(bytes: number) {
    this.loaded += bytes;
    if (this.total) this.bar.style.width = Math.min(100, this.loaded / this.total * 100) + '%';
  }

  preparing() { this.step.textContent = '焚き火と音の支度をしています'; }

  readonly note = (text: string) => {
    this.toast.textContent = text;
    this.toast.hidden = false;
    clearTimeout(this.hideNote);
    this.hideNote = window.setTimeout(() => this.toast.hidden = true, 9000);
  };

  private message(text: string, reload: boolean) {
    this.hud.hidden = true;
    this.say.className = 'over';
    this.say.textContent = text;
    this.say.hidden = false;
    if (!reload) return;
    const button = document.createElement('button');
    button.textContent = '読み込み直す';
    button.onclick = () => location.reload();
    this.say.append(button);
  }

  readonly stopped = (error: unknown) => {
    console.error(error);
    clearTimeout(this.retry);
    this.failed = true;
    this.message('動かせませんでした\n' + (error instanceof Error ? error.message : String(error)), true);
  };

  lost() {
    if (this.failed) return;
    clearTimeout(this.retry);
    this.message('画面を描き直しています', false);
    this.retry = window.setTimeout(() =>
      this.message('描画が止まりました。ページを読み込み直してください。\n記録帳に書いた料理は残ります', true), 6000);
  }

  ready() {
    clearTimeout(this.retry);
    if (!this.failed) { this.say.hidden = true; this.hud.hidden = false; }
  }

  fit(canvas: HTMLCanvasElement, most: number, thumb: boolean) {
    const wide = document.getElementById('wide')!;
    const turn = document.getElementById('turn')!;
    const fit = () => {
      const w = innerWidth, h = innerHeight;
      const across = Math.min(w, h * 16 / 9), high = across * 9 / 16;
      // The same logical font is used for positioning and drawing the labels.
      // Keep touch text at least 13 CSS pixels tall, independent of DPR.
      this.cardFont = Math.max(38, Math.ceil(13 * 1080 / Math.max(1, Math.floor(high) || 390)));
      this.hud.style.transform = 'translate(-50%, -50%) scale(' + across / 1920 + ')';
      canvas.style.width = across + 'px';
      canvas.style.height = high + 'px';
      const rows = Math.max(180, Math.min(most, Math.round(high * devicePixelRatio)));
      const columns = Math.round(rows * 16 / 9);
      if (canvas.height !== rows || canvas.width !== columns) {
        canvas.width = columns;
        canvas.height = rows;
      }
      const left = (w - across) / 2, top = (h - high) / 2;
      turn.hidden = !thumb || h <= w;
      turn.style.top = top + high + 18 + 'px';
      wide.hidden = !document.fullscreenEnabled || !!document.fullscreenElement;
      const [x, y] = left >= 48 ? [w - 46, h - 56] : top >= 56 ? [w - 52, top + high + 8]
        : [left + across * (thumb ? 1 : .925) - 56, top + high * .04];
      wide.style.left = x + 'px';
      wide.style.top = y + 'px';
    };
    window.addEventListener('resize', fit);
    document.addEventListener('fullscreenchange', fit);
    fit();
    wide.onclick = async () => {
      try { await document.documentElement.requestFullscreen({ navigationUI: 'hide' }); }
      catch { this.note('このブラウザでは全画面にできません'); return; }
      const orientation = screen.orientation as ScreenOrientation & { lock?(mode: 'landscape'): Promise<void> };
      orientation?.lock?.('landscape').catch(() => {});
    };
  }
}
