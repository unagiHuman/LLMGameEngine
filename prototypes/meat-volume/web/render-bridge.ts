// The page methods called by imports.js. Only this adapter knows the byte
// addresses and record layouts sent by ForwardWindowPresenter in Engine.cs.
class MeatPage implements BrowserPage {
  memory?: () => number;
  keep?: boolean;
  round?: FrameRequestCallback;
  album!: BrowserPage['album'] & { all(): void; take(data: Uint8Array, text: string): void };
  store!: BrowserPage['store'];
  sound!: BrowserPage['sound'] & { demand(): number; play(pcm: Int16Array): void };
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

  mesh(heap: Uint8Array, slot: number, vertices: number, count: number, capacity: number,
       indices: number, many: number, colors: number, tinted: number) {
    this.upload(slot, meshViews(heap, vertices, count, capacity, indices, many, colors, tinted));
  }

  upload(slot: number, upload: MeshUpload) {
    const start = this.stats && performance.now();
    this.renderer.mesh(slot, upload);
    if (this.stats) this.stats.drawMs += performance.now() - start!;
    this.sent += upload.vertices.byteLength + (upload.indices?.byteLength ?? 0) + (upload.colors?.byteLength ?? 0);
  }

  draw(_heap: Uint8Array, ints: Int32Array, floats: Float32Array, view: number,
       items: number, many: number, lamps: number, lit: number, corners: number,
       points: number, runs: number, count: number) {
    this.present(frameViews(ints, floats, view, items, many, lamps, lit, corners, points, runs, count));
  }

  present(packet: PackedScene) {
    const { view, lights, transforms, corners, overlays } = packet;
    // The first four words of each transform already encode the draw item.
    const ints = new Int32Array(transforms.buffer, transforms.byteOffset, transforms.length);
    const stride = 20, many = transforms.length / stride;
    for (let n = 0, at = 0; n < many; n++, at += stride) {
      const item = this.items[n] ??= { slot: 0, material: 0, count: 0, shadow: false, worldOffset: at + 4 };
      item.slot = ints[at];
      item.material = ints[at + 1];
      item.count = ints[at + 2];
      item.shadow = !!ints[at + 3];
    }
    this.items.length = many;
    for (let n = 0, at = 0; at < overlays.length; n++, at += 3) {
      const run = this.runs[n] ??= { image: 0, first: 0, count: 0 };
      run.image = overlays[at];
      run.first = overlays[at + 1];
      run.count = overlays[at + 2];
    }
    this.runs.length = overlays.length / 3;
    const begin = this.stats && performance.now();
    if (this.renderer.draw({
      view, night: !!view[39], lights, items: this.items, transforms, corners, runs: this.runs,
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

// Synchronous drawing borrows WASM memory. A worker copies exactly these
// ranges into its transferable packet before returning to the solver.
function meshViews(heap: Uint8Array, vertices: number, count: number, capacity: number,
                   indices: number, many: number, colors: number, tinted: number): MeshUpload {
  const { buffer, byteOffset } = heap;
  return {
    vertexCapacity: capacity,
    vertices: new Float32Array(buffer, byteOffset + vertices, count * 8),
    indices: indices ? new Uint32Array(buffer, byteOffset + indices, many) : undefined,
    colors: colors ? new Float32Array(buffer, byteOffset + colors, count * 4) : undefined,
    tinted: !!tinted,
  };
}

type PackedScene = Pick<SceneFrame, 'view' | 'lights' | 'transforms' | 'corners'> & { overlays: Int32Array };

function frameViews(ints: Int32Array, floats: Float32Array, view: number,
                    items: number, many: number, lamps: number, lit: number, corners: number,
                    points: number, runs: number, count: number): PackedScene {
  const range = (at: number, size: number) => floats.subarray(at >>> 2, (at >>> 2) + size);
  return {
    view: range(view, 56), lights: range(lamps, lit * 8), transforms: range(items, many * 20),
    corners: range(corners, points * 8), overlays: ints.subarray(runs >>> 2, (runs >>> 2) + count * 3),
  };
}
