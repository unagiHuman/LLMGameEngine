// Optional live diagnostics. Frame time is synchronous work, not GPU time.
class RenderStats {
  drawMs = 0;
  private readonly panel = document.createElement('pre');
  private readonly rows: number[][] = [];
  private readonly history: string[] = [];
  private warmup = 120;

  constructor(private readonly renderer: GameRenderer) {
    this.panel.style.cssText = 'position:fixed;bottom:0;left:0;margin:0;background:#111e;color:white;font:11px monospace;z-index:1000;pointer-events:none';
    document.body.append(this.panel);
    const reset = () => {
      this.warmup = 120;
      this.rows.length = this.history.length = 0;
      this.panel.textContent = '計測準備中 120 frames';
    };
    document.addEventListener('visibilitychange', reset);
    window.addEventListener('pointerup', reset, true);
    window.addEventListener('resize', reset);
    reset();
  }

  record(interval: number, frame: number, page: BrowserPage) {
    const draw = this.drawMs;
    this.drawMs = 0;
    if (document.hidden || this.warmup-- > 0) return;
    this.rows.push([interval, frame, draw, page.sent, page.drawn]);
    if (this.rows.length < 180) return;
    const q = (index: number, p = .5) => this.rows.map(row => row[index]).sort((a,b) => a-b)[Math.ceil(this.rows.length * p) - 1];
    const pair = (index: number) => q(index).toFixed(2) + '/' + q(index, .95).toFixed(2);
    const heap = (performance as Performance & {memory?: {usedJSHeapSize: number}}).memory;
    const buffers = this.renderer.meshBufferBytes;
    const stats = [pair(0), pair(1), pair(2), this.rows.filter(row => row[0] > 20).length,
      q(3), q(4), this.renderer.meshCopyBytes ?? 0, heap?.usedJSHeapSize ?? '-', page.memory?.() ?? '-'];
    if (buffers !== undefined) stats.push(buffers);
    this.rows.length = 0;
    this.history.push(stats.join(' '));
    if (this.history.length > 4) this.history.shift();
    const mode = this.renderer instanceof WebGL2Renderer && this.renderer.constructor === WebGL2Renderer ? 'WebGL2' : 'Three';
    const header = mode + ' ' + page.canvas.width + 'x' + page.canvas.height +
      ' n=180 p50/p95 ms: RAF frame draw >20 sent items meshCopy heap wasm' +
      (buffers === undefined ? '' : ' meshBuffer') + ' (B)';
    this.panel.textContent = [header, ...this.history].join('\n');
    console.info(header, this.history.at(-1));
  }
}
