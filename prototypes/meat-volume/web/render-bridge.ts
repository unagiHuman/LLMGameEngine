// The page methods called by imports.js. Only this adapter knows the byte
// addresses and record layouts sent by ForwardWindowPresenter in Engine.cs.
class MeatPage implements BrowserPage {
  album!: BrowserPage['album'] & { take(data: Uint8Array, text: string): void };
  store!: BrowserPage['store'];
  sound!: BrowserPage['sound'];
  stopped!: (error: unknown) => void;
  first!: () => void;
  lost?: () => void;
  back?: () => void;
  renew?: () => void;
  resume?: () => void;
  gone = false;
  times: number[][] = [];
  sent = 0;
  drawn = 0;
  heard = 0;
  pictures = 0;
  readonly stats?: RenderStats;

  private readonly items: RenderItem[] = [];
  private readonly runs: OverlayRun[] = [];

  constructor(readonly canvas: HTMLCanvasElement, private readonly renderer: GameRenderer) {
    if (new URLSearchParams(location.search).get('stats') === '1') this.stats = new RenderStats(renderer);
    renderer.onContext(() => {
      this.gone = true;
      this.lost?.();
    }, () => {
      try {
        renderer.rebuild();
        this.renew?.(); // invalidate C# mesh slots before the next frame
        this.gone = false;
        this.back?.();
        this.resume?.();
      } catch (error) {
        this.gone = true;
        this.stopped(error);
      }
    });
  }

  program(name: string, glsl: string, lit: number, lamps: number) {
    this.renderer.program(name, glsl, !!lit, !!lamps);
  }

  material(id: number, line: string, clear: number) {
    const [name, ...pairs] = line.split(' ');
    const images = pairs.map((pair): [string, number] => {
      const [key, value] = pair.split('=');
      return [key, Number(value)];
    });
    this.renderer.material(id, { name, images, clear: !!clear });
  }

  texture(id: number, w: number, h: number, rgba: Uint8Array, srgb: number, mips: number, repeat: number) {
    this.renderer.texture(id, w, h, rgba, !!srgb, !!mips, !!repeat);
  }

  text(id: number, text: string, size: number, w: number, h: number, middle: number, weight: number) {
    this.renderer.text(id, text, size, w, h, !!middle, weight);
  }

  freeTexture(id: number) { this.renderer.freeTexture(id); }
  freeMesh(slot: number) { this.renderer.freeMesh(slot); }

  mesh(heap: Uint8Array, slot: number, vertices: number, count: number,
       indices: number, many: number, colors: number, tinted: number) {
    const { buffer, byteOffset } = heap;
    const upload = {
      vertices: new Float32Array(buffer, byteOffset + vertices, count * 8),
      indices: indices ? new Uint32Array(buffer, byteOffset + indices, many) : undefined,
      colors: colors ? new Float32Array(buffer, byteOffset + colors, count * 4) : undefined,
      tinted: !!tinted,
    };
    const start = this.stats && performance.now();
    this.renderer.mesh(slot, upload);
    if (this.stats) this.stats.drawMs += performance.now() - start!;
    this.sent += upload.vertices.byteLength + (upload.indices?.byteLength ?? 0) + (upload.colors?.byteLength ?? 0);
  }

  draw(_heap: Uint8Array, ints: Int32Array, floats: Float32Array, view: number,
       items: number, many: number, lamps: number, lit: number, corners: number,
       points: number, runs: number, count: number) {
    // Reuse numeric records, never the heap views. Matrices stay in place
    // so we don't need a new array or a 64-byte copy per instance.
    const start = items >>> 2, stride = 20;
    for (let n = 0, at = start; n < many; n++, at += stride) {
      const item = this.items[n] ??= { slot: 0, material: 0, count: 0, shadow: false, worldOffset: n * stride + 4 };
      item.slot = ints[at];
      item.material = ints[at + 1];
      item.count = ints[at + 2];
      item.shadow = !!ints[at + 3];
    }
    this.items.length = many;
    for (let n = 0, at = runs >>> 2; n < count; n++, at += 3) {
      const run = this.runs[n] ??= { image: 0, first: 0, count: 0 };
      run.image = ints[at];
      run.first = ints[at + 1];
      run.count = ints[at + 2];
    }
    this.runs.length = count;
    const camera = floats.subarray(view >>> 2, (view >>> 2) + 56);
    const begin = this.stats && performance.now();
    if (this.renderer.draw({
      view: camera, night: !!camera[39],
      lights: floats.subarray(lamps >>> 2, (lamps >>> 2) + lit * 8),
      items: this.items, transforms: floats.subarray(start, start + many * stride),
      corners: floats.subarray(corners >>> 2, (corners >>> 2) + points * 8),
      runs: this.runs,
    })) {
      this.drawn = many;
      this.pictures++;
      if (this.stats) this.stats.drawMs += performance.now() - begin!;
    }
  }

  read(rgba: Uint8Array) {
    const pixels = this.renderer.pixels(false), row = 1920 * 4;
    for (let y = 0; y < 1080; y++) {
      rgba.set(pixels.subarray((1079 - y) * row, (1080 - y) * row), y * row);
    }
  }

  photo(text: string) { this.album.take(this.renderer.pixels(true), text); }
}
