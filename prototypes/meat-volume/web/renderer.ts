// Renderers consume these views synchronously. Copy any data needed after
// returning (including texture pixels for recovery). No WASM addresses escape.
interface MeshUpload {
  guides?: Float32Array;
  vertexCapacity: number; // GPU storage in vertices, independent of the live prefix
  vertices: Float32Array; // xyz, normal xyz, uv
  indices?: Uint32Array; // absent = keep this slot's index buffer
  colors?: Float32Array; // absent = no new rgba data
  tinted: boolean;       // whether to use the color buffer this time
}

interface RenderMaterial {
  name: string;
  clear: boolean;
  images: [string, number][];
}

interface RenderItem {
  slot: number;
  material: number;
  count: number;
  shadow: boolean;
  worldOffset: number; // start of 16 floats in transforms
}

interface OverlayRun { image: number; first: number; count: number }

interface SceneFrame {
  view: Float32Array; // view-projection, light view-projection, six vec4s (Engine.cs View)
  night: boolean;
  lights: Float32Array; // pairs of vec4s: position/range and color/type
  items: readonly RenderItem[];
  transforms: Float32Array;
  corners: Float32Array; // xy, uv, rgba
  runs: readonly OverlayRun[];
}

interface GameRenderer {
  readonly meshCopyBytes?: number;
  readonly meshBufferBytes?: number; // payload of the live WebGL buffers, excluding driver overhead
  onContext(lost: () => void, restored: () => void): void;
  rebuild(): void;
  program(name: string, glsl: string, lit: boolean, lamps: boolean): void;
  material(id: number, value: RenderMaterial): void;
  texture(id: number, w: number, h: number, rgba: Uint8Array, srgb: boolean, mips: boolean, repeat: boolean): void;
  text(id: number, text: string, size: number, w: number, h: number, middle: boolean, weight: number): void;
  freeTexture(id: number): void;
  mesh(slot: number, upload: MeshUpload): void;
  freeMesh(slot: number): void;
  draw(frame: SceneFrame): boolean;
  pixels(release: boolean): Uint8Array; // 1920x1080 RGBA, bottom row first
}

function createRenderer(canvas: HTMLCanvasElement,
    light: { night: ArrayBuffer; room: ArrayBuffer; table: ArrayBuffer }, three: object | null): GameRenderer {
  // Null is reserved for the explicit WebGL2 comparison mode.
  return three === null ? new WebGL2Renderer(canvas, light) : createThreeRenderer(three, canvas, light);
}
