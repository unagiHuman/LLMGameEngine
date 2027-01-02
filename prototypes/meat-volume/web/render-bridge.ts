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
  /** The evening, and the fire that is made by hand before the game's own yard opens. */
  mark = ''; // of the program, '' when it is not known
  readonly craft: CraftYard;

  private readonly items: RenderItem[] = [];
  private readonly runs: OverlayRun[] = [];

  constructor(readonly canvas: HTMLCanvasElement, private readonly renderer: GameRenderer) {
    if (new URLSearchParams(location.search).get('stats') === '1') this.stats = new RenderStats(renderer);
    this.studio = new PhotoStudio(canvas, text => this.album.take(this.renderer.pixels(true), text));
    this.loupe = new FingerLoupe(canvas);
    // The name of a second program only says that the thing shines.
    renderer.program('craft', surfaceGlsl.craft, true, true);
    renderer.program('craftChosen', '#define CHOSEN\n' + surfaceGlsl.craft, true, true);
    renderer.program('craftAir', surfaceGlsl.craftAir, false, false);
    this.craft = new CraftYard(canvas, (slot, mesh) => { renderer.mesh(slot, mesh); this.sent += mesh.vertices.byteLength; }, noise => {
      const images: [string, number][] = [['noise', noise]];
      renderer.material(39, { name: 'camp', images, clear: false });
      renderer.material(40, { name: 'craft', images, clear: false });
      renderer.material(41, { name: 'craftChosen', images, clear: false });
      renderer.material(42, { name: 'craftAir', images, clear: true });
    }, () => (this.sound as unknown as { context?: AudioContext }).context);
    CookingHud.fireFirst = () => this.craft.wanted;
    this.craft.photo = (text, from) => this.photo(text, from);
    renderer.onContext(() => {
      this.gone = true;
      this.lost?.();
    }, () => {
      try {
        renderer.rebuild();
        this.craft.lost();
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
    // The deer stage only names its surfaces. Earlier stages still send the text.
    this.renderer.program(name, glsl || surfaceGlsl[name], !!lit, !!lamps);
  }

  material(id: number, line: string, clear: number) {
    const [name, ...pairs] = line.split(' ');
    const images = pairs.map((pair): [string, number] => {
      const [key, value] = pair.split('=');
      return [key, Number(value)];
    });
    this.renderer.material(id, { name, images, clear: !!clear });
    this.craft.learn(id, name, images);
  }

  /** What lies in the pit of this yard, see WebCampfire.cs. */
  craftState(state: number, x: number, y: number, z: number, bottom: number) { this.craft.pit(state, [x, y, z], bottom); }

  texture(id: number, w: number, h: number, rgba: Uint8Array, srgb: number, mips: number, repeat: number) {
    this.renderer.texture(id, w, h, rgba, !!srgb, !!mips, !!repeat);
  }

  text(id: number, text: string, size: number, w: number, h: number, middle: number, weight: number) {
    this.renderer.text(id, text, size, w, h, !!middle, weight);
  }

  freeTexture(id: number) { this.renderer.freeTexture(id); }
  // Solver slots are positive. Their optional guide meshes use negative slots.
  private readonly guideCounts = new Map<number, number>();
  private readonly guides = new WorkshopGuides();
  private readonly deer = new DeerView();
  /** The deer can be drawn up while the game itself still loads. */
  prepare() { this.deer.prepare(); }
  freeMesh(slot: number) {
    if (this.guideCounts.delete(slot)) this.renderer.freeMesh(-slot);
    this.renderer.freeMesh(slot);
  }

  mesh(heap: Uint8Array, slot: number, vertices: number, count: number, capacity: number,
       indices: number, many: number, colors: number, tinted: number, guides: number, length: number) {
    this.upload(slot, meshViews(heap, vertices, count, capacity, indices, many, colors, tinted, guides, length));
  }

  upload(slot: number, upload: MeshUpload) {
    const start = this.stats && performance.now();
    if (upload.vertices.length) { this.renderer.mesh(slot, upload); this.craft.watch(slot, upload.vertices); }
    if (upload.guides) {
      const mesh = upload.guides[0] === DeerView.tag ? this.deer.build(upload.guides) : this.guides.build(upload.guides);
      this.renderer.mesh(-slot,mesh);
      this.guideCounts.set(slot,mesh.indices.length);
      this.sent += upload.guides.byteLength;
    } else if (this.guideCounts.delete(slot)) this.renderer.freeMesh(-slot);
    if (this.stats) this.stats.drawMs += performance.now() - start!;
    this.sent += upload.vertices.byteLength + (upload.indices?.byteLength ?? 0) + (upload.colors?.byteLength ?? 0);
  }

  draw(_heap: Uint8Array, ints: Int32Array, floats: Float32Array, view: number,
       items: number, many: number, lamps: number, lit: number, corners: number,
       points: number, runs: number, count: number) {
    this.present(frameViews(ints, floats, view, items, many, lamps, lit, corners, points, runs, count));
  }

  present(given: PackedScene) {
    this.craft.posing = this.studio.active ? this.studio.distance : 0;
    const packet = this.craft.picture(given);
    const { view, lights, transforms, corners, overlays } = packet;
    // Complete the render uniforms on the consumer, after worker transfer.
    // Matrix4x4 is row-major. View depth is B / (depth + A).
    view[52] = -(view[2]*view[3] + view[6]*view[7] + view[10]*view[11]);
    view[53] = view[14] + view[52]*view[15];
    view[54] = lights.length / 8;
    // The first four words of each transform already encode the draw item.
    const ints = new Int32Array(transforms.buffer, transforms.byteOffset, transforms.length);
    const stride = 20, many = transforms.length / stride;
    let used = 0;
    const add = (slot: number, count: number, at: number) => {
      const item = this.items[used++] ??= { slot: 0, material: 0, count: 0, shadow: false, worldOffset: at + 4 };
      item.worldOffset = at + 4;
      item.slot = slot;
      item.material = ints[at + 1];
      item.count = count;
      // The four opaque base materials cast by default. Other slots opt in.
      item.shadow = !!ints[at + 3] || item.material < 3 || item.material === 4;
    };
    for (let n = 0, at = 0; n < many; n++, at += stride) {
      const slot = ints[at], count = ints[at+2], guides = this.guideCounts.get(slot);
      if (count) add(slot,count,at);
      if (guides) add(-slot,guides,at);
    }
    this.items.length = used;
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
      this.drawn = used;
      const spot = this.craft.active ? this.craft.underFinger : this.holds ? true : undefined;
      this.loupe.update(this.studio.active || this.album.open ? undefined : spot);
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

  /** The player looks for the view first. */
  photo(text: string, from: Pose) { this.studio.open(text, from); }
  readonly studio: PhotoStudio;
  /** Something is carried with the finger that is down, see loupe.ts. */
  holds = false;
  private readonly loupe: FingerLoupe;
}

// Synchronous drawing borrows WASM memory. A worker copies exactly these
// ranges into its transferable packet before returning to the solver.
function meshViews(heap: Uint8Array, vertices: number, count: number, capacity: number,
                   indices: number, many: number, colors: number, tinted: number, guides: number, length: number): MeshUpload {
  const { buffer, byteOffset } = heap;
  return {
    guides: length ? new Float32Array(buffer, byteOffset + guides, length) : undefined,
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
