// Optional live diagnostics. Frame time is synchronous work, not GPU time.
class RenderStats {
  drawMs = 0;
  workerMs = 0;
  transfer = 0;
  ageMs = 0;
  reused = false;
  asyncMode = false;
  private sample?: number;
  private releasedBatch?: number;
  private stroke?: {
    action: string; start: number; release?: number; tail: number; releaseMs?: number;
    intervals: number[]; work: number[]; input: number[];
    worker: number[]; reused: number; bytes: number;
  };

  // Input latency ends at the first draw submission containing this batch,
  // including the trip through the worker. This does not measure scanout.
  point(kind: PointerKind) {
    const now = performance.now();
    if (kind === PointerKind.Down) this.start('stroke', now);
    const s = this.stroke;
    if (!s || s.release != null) return;
    this.sample ??= now;
    if (kind !== PointerKind.Down && kind !== PointerKind.Move) s.release = now;
  }

  private start(action: string, start: number) {
    this.releasedBatch = undefined;
    this.sample = start;
    this.stroke = {action, start, tail: 180, intervals: [], work: [], input: [], worker: [], reused: 0, bytes: 0};
  }

  command(request: number) {
    const now = performance.now();
    this.start('command=' + request, now);
    this.stroke!.release = now;
  }

  takeInput() {
    const at = this.sample;
    if (this.stroke?.release != null && at != null) this.releasedBatch = at;
    this.sample = undefined;
    return at;
  }

  applied(at?: number) {
    const s = this.stroke;
    if (!s || at == null || at < s.start) return;
    const now = performance.now();
    s.input.push(now - at);
    if (s.release != null && at === this.releasedBatch) s.releaseMs = now - s.release;
  }

  private trace(interval: number, frame: number, sent: number) {
    const s = this.stroke;
    if (!s) return;
    s.intervals.push(interval);
    s.work.push(frame);
    s.bytes += sent;
    if (this.reused) s.reused++;
    else if (this.asyncMode) s.worker.push(this.workerMs);
    // Count fresh simulation results so a stalled worker cannot shorten the sample.
    if (s.releaseMs != null && !this.reused) s.tail--;
    if (s.intervals.length < 1200 && s.tail > 0) return;
    const summary = (values: number[]) => {
      values.sort((a,b) => a-b);
      return [.5, .95, 1].map(p => values[Math.ceil(values.length * p) - 1]?.toFixed(1) ?? '-').join('/');
    };
    console.info('gesture ' + (this.asyncMode ? 'worker' : 'sync') +
      ' ' + s.action + ' n=' + s.intervals.length + ' reused=' + s.reused + ' meshBytes=' + s.bytes +
      ' over20=' + s.intervals.filter(v => v > 20).length +
      ' ms p50/p95/max RAF=' + summary(s.intervals) + ' main=' + summary(s.work) +
      ' worker=' + summary(s.worker) + ' input=' + summary(s.input) +
      ' release=' + (s.releaseMs?.toFixed(1) ?? '-'));
    this.stroke = undefined;
  }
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
    this.trace(interval, frame, page.sent);
    const draw = this.drawMs;
    const worker = this.workerMs, transfer = this.transfer;
    this.workerMs = this.transfer = 0;
    this.drawMs = 0;
    if (document.hidden || this.warmup-- > 0) return;
    this.rows.push([interval, frame, draw, page.sent, page.drawn, worker, transfer, this.ageMs, +this.reused]);
    if (this.rows.length < 180) return;
    const q = (index: number, p = .5) => this.rows.map(row => row[index]).sort((a,b) => a-b)[Math.ceil(this.rows.length * p) - 1];
    const pair = (index: number) => q(index).toFixed(2) + '/' + q(index, .95).toFixed(2);
    const heap = (performance as Performance & {memory?: {usedJSHeapSize: number}}).memory;
    const buffers = this.renderer.meshBufferBytes;
    const stats = [pair(0), pair(1), pair(2), this.rows.filter(row => row[0] > 20).length,
      q(3), q(4), this.renderer.meshCopyBytes ?? 0, heap?.usedJSHeapSize ?? '-', page.memory?.() ?? '-'];
    if (buffers !== undefined) stats.push(buffers);
    if (this.asyncMode) stats.push(pair(5), q(6), pair(7), this.rows.filter(r => r[8]).length);
    this.rows.length = 0;
    this.history.push(stats.join(' '));
    if (this.history.length > 4) this.history.shift();
    const mode = this.renderer instanceof WebGL2Renderer && this.renderer.constructor === WebGL2Renderer ? 'WebGL2' : 'Three';
    const header = mode + ' ' + page.canvas.width + 'x' + page.canvas.height +
      ' n=180 p50/p95 ms: RAF frame draw >20 sent items meshCopy heap wasm' +
      (buffers === undefined ? '' : ' meshBuffer') + ' (B)' + (this.asyncMode ? ' workerMs transferB ageMs reused' : ' sync');
    this.panel.textContent = [header, ...this.history].join('\n');
    console.info(header, this.history.at(-1));
  }
}
