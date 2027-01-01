// The deer for the model viewer of the engine (tools/model-viewer, "engine model"): the parts
// of deer.ts with the surfaces and the light of the game, turned about and stopped at will.
// Only web/model.sh builds this file. In the game C# owns the trunk, because it can be cut there.
// Here the uncut trunk is filled in from the same outlines.
declare const THREE: any;
declare function lightCubes(three: any, data: ArrayBuffer): { soft: any; sharp: any };
declare function surfaceShader(glsl: string, lit: boolean, lamps: boolean): string;
type Files = { night: ArrayBuffer; table: ArrayBuffer; fibre: ArrayBuffer; grain: ArrayBuffer };
type Pose = { state: string; t: number };
type Asked = { renderer: any };

/** The trunk with the thighs and the shoulders as one body before any cut: the field that MeatFlank.Whole fills. */
class DeerTrunk {
  static readonly cell = .0048;
  readonly places: Vec[] = [];
  readonly normals: Vec[] = [];
  readonly faces: [number, number, number][] = [];

  constructor(private readonly outline: DeerOutline, private readonly swell: number) { this.build(); }

  private static row(rows: Float64Array, wide: number, x: number) {
    const t = Math.min(DeerOutline.rows - 1, Math.max(0, (x - DeerOutline.from) / .005)), n = Math.min(DeerOutline.rows - 2, Math.trunc(t)) * wide;
    if (wide === 4 && (rows[n] === 0 || rows[n + 4] === 0)) return;
    return Array.from({ length: wide }, (_, k) => lerp(rows[n + k], rows[n + wide + k], t - n / wide));
  }
  private static oval(y: number, z: number, a: number, b: number) {
    const r = Math.hypot(y / a, z / b);
    return r < 1e-6 ? -Math.min(a, b) : (r - 1) * r / Math.hypot(y / (a * a), z / (b * b));
  }
  private static join(a: number, b: number) { const h = Math.max(.014 - Math.abs(a - b), 0) / .014; return Math.min(a, b) - h * h * .014 / 4; }
  /** How far outside the body a place of the plane at x is. */
  private section(x: number) {
    const [out, round, off] = DeerTrunk.row(this.outline.trunk, 3, x)!, thigh = DeerTrunk.row(this.outline.thigh, 4, x);
    const shoulder = x > -.19 || x < -.44 ? undefined : DeerTrunk.row(this.outline.shoulder, 4, x);
    return (y: number, z: number) => {
      y = Math.abs(y);
      let d = DeerTrunk.oval(y, z - off, out, round);
      if (x < -.50) d -= faceRelief((x + meatHigh) / deerSize, Math.atan2((z - off) / round, y / out));
      for (const limb of [thigh, shoulder]) if (limb) d = DeerTrunk.join(d, DeerTrunk.oval(y - limb[2], z - limb[3], limb[0], limb[1]));
      return d - this.swell;
    };
  }
  private at(p: Vec) { return this.section(p[0])(p[1], p[2]); }
  private slope(p: Vec): Vec {
    const e = .0006, d = (k: number) => { const a: Vec = [...p], b: Vec = [...p]; a[k] += e; b[k] -= e; return this.at(a) - this.at(b); };
    return unit([d(0), d(1), d(2)]);
  }

  /** One point in every cell that the surface crosses, drawn onto it, and a face between each four neighbours. */
  private build() {
    const s = DeerTrunk.cell, nx = Math.ceil((meatTail - meatFront) / s), ny = 64, nz = 76, y0 = -ny / 2 * s, z0 = -nz / 2 * s;
    const wide = ny + 1, high = nz + 1, layer = wide * high, field = new Float32Array((nx + 1) * layer), id = new Int32Array((nx + 1) * layer).fill(-1);
    const step = (meatTail - meatFront) / nx;
    for (let i = 0; i <= nx; i++) {
      const at = this.section(meatFront + i * step);
      // Far from the surface the next places lie on the same side.
      for (let j = 0; j < wide; j++) for (let k = 0; k < high;) {
        const d = at(y0 + j * s, z0 + k * s), o = i * layer + j * high, to = Math.min(high, k + 1 + Math.trunc(Math.abs(d) / s * .3));
        field.fill(d, o + k, o + to);
        k = to;
      }
    }
    for (let i = 0; i < nx; i++) for (let j = 0; j < ny; j++) for (let k = 0; k < nz; k++) {
      const o = i * layer + j * high + k, sum: Vec = [0, 0, 0];
      let many = 0;
      for (let c = 0; c < 8; c++) for (let axis = 0; axis < 3; axis++) {
        if (c >> axis & 1) continue;
        const to = c | 1 << axis, a = field[o + this.corner(c, layer, high)], b = field[o + this.corner(to, layer, high)];
        if (a < 0 === b < 0) continue;
        const t = a / (a - b);
        for (let n = 0; n < 3; n++) sum[n] += (c >> n & 1) + (n === axis ? t : 0);
        many++;
      }
      if (!many) continue;
      let p: Vec = [meatFront + (i + sum[0] / many) * step, y0 + (j + sum[1] / many) * s, z0 + (k + sum[2] / many) * s], n = this.slope(p);
      for (let turn = 0; turn < 2; turn++) { p = sub(p, times(n, this.at(p))); n = this.slope(p); }
      id[o] = this.places.length;
      this.places.push(p); this.normals.push(n);
    }
    const stride = [layer, high, 1];
    for (let i = 0; i < nx; i++) for (let j = 1; j < ny; j++) for (let k = 1; k < nz; k++) for (let axis = 0; axis < 3; axis++) {
      const o = i * layer + j * high + k, u = stride[(axis + 1) % 3], v = stride[(axis + 2) % 3], inside = field[o] < 0;
      if (i === 0 && axis !== 0 || inside === field[o + stride[axis]] < 0) continue;
      const [a, b, c, d] = [o, o - u, o - u - v, o - v].map(n => id[n]);
      if (Math.min(a, b, c, d) < 0) continue;
      if (inside) this.faces.push([a, b, c], [a, c, d]); else this.faces.push([a, c, b], [a, d, c]);
    }
  }
  private corner(c: number, layer: number, high: number) { return (c & 1 ? layer : 0) + (c & 2 ? high : 0) + (c & 4 ? 1 : 0); }
}

/** The hide of the uncut trunk with its guard hairs, as MeatSkin.cs draws it, and the flesh below. */
class DeerBody {
  private static readonly hairs = 5;
  readonly hide = new DeerShape();
  readonly flesh = new DeerShape();

  constructor(foot: Vec) {
    const body = new DeerTrunk(deer.outline, .0027), { hide } = this;
    for (let n = 0; n < body.places.length; n++) {
      const p = body.places[n], [tone, pale] = deer.hide.summer(...p);
      DeerBody.point(hide, p, body.normals[n], tone + 2.9, 2, DeerBody.fur(p, pale));
    }
    for (const f of body.faces) hide.i.push(...f);
    body.faces.forEach((f, n) => this.comb(body, f, n));
    const meat = new DeerTrunk(deer.outline, -.0015);
    meat.places.forEach((p, n) => DeerBody.point(this.flesh, p, meat.normals[n], 0, 0, [.6875 + .75 * p[0], .5 + p[1] / .48, .89 + .625 * p[2], 0]));
    for (const f of meat.faces) this.flesh.i.push(...f);
    hide.hang(foot); this.flesh.hang(foot);
  }
  /** From the measures of the meat back to those of the drawing. */
  private static point(s: DeerShape, p: Vec, n: Vec, u: number, v: number, colour: number[]) {
    s.v.push((p[2] + meatAcross) / deerSize, (p[0] + meatHigh) / deerSize, p[1] / deerSize, n[2], n[0], n[1], u, v);
    s.c.push(...colour);
  }
  private static fur(p: Vec, pale: number) { return [.5 + (p[0] + .25) * .72, .5 + p[1] * 2, .5 + p[2] * 2, clamp01(pale)]; }

  /** Guard hairs in pairs: from the withers back along the ribs, turning down on the flank. */
  private comb(body: DeerTrunk, [a, b, c]: [number, number, number], f: number) {
    const o = body.places[a], ab = sub(body.places[b], o), ac = sub(body.places[c], o), face = cross(ab, ac);
    if (dot(face, face) < 1e-20) return;
    const normal = unit(face), neck = clamp01((-o[0] - .32) * 8), thigh = clamp01((o[0] - .016) * 8), flank = clamp01((o[2] + .085) * 7);
    const lie: Vec = [1 - .44 * thigh, 0, .10 + .38 * flank - .30 * neck + .51 * thigh], nap = deer.hide.nap(...o) * (.77 + .19 * (1 - flank) + .08 * neck);
    const way = unit(sub(lie, times(normal, dot(lie, normal)))), side = cross(normal, way), sweep = .30 * (grain(o, 81) - .5);
    const shades = [a, b, c].map(n => deer.hide.summer(...body.places[n]));
    let seed = Math.imul(f, 2654435761 | 0) + 77 >>> 0;
    const next = () => { seed ^= seed << 13; seed ^= seed >>> 17; seed ^= seed << 5; return (seed & 0xffffff) / 16777216; };
    let u = 0, v = 0, turn = 0, light = 0, length = 0, lift = 0;
    for (let k = 0; k < DeerBody.hairs; k++) {
      if (!(k & 1)) {
        u = next(); v = next(); if (u + v > 1) [u, v] = [1 - u, 1 - v];
        turn = sweep + .24 * (next() - .5); light = .36 * (next() - .5);
        length = .0071 * nap * (.86 + .28 * next()); lift = .174 * (.79 + .42 * next());
      }
      const r = clamp01(u + .12 * (next() - .5)), s = Math.min(1 - r, Math.max(0, v + .12 * (next() - .5)));
      const forward = unit(add(way, times(side, turn + .13 * (next() - .5)))), reach = Math.min(length * (.95 + .10 * next()), meatTail - o[0] + .002);
      const root = add(add(add(o, times(ab, r)), times(ac, s)), times(normal, .000035)), tip = add(root, add(times(forward, reach), times(normal, lift * reach)));
      const at = (n: 0 | 1) => shades[0][n] + (shades[1][n] - shades[0][n]) * r + (shades[2][n] - shades[0][n]) * s, roll = next() - .5;
      const spread = times(unit(add(cross(normal, forward), times(normal, roll))), .000158 * (.75 + .46 * next()));
      const tone = clamp01(at(0) + .42 * light + .092 * (next() - .5)) + 2.9, colour = DeerBody.fur(root, at(1) + .21 * roll + .39 * light);
      const shine = add(body.normals[a], times(cross(normal, unit(ab)), roll * .26)), first = this.hide.count;
      DeerBody.point(this.hide, sub(root, spread), shine, 10, tone, colour);
      DeerBody.point(this.hide, tip, shine, 11, tone, colour);
      DeerBody.point(this.hide, add(root, spread), shine, 10, tone, colour);
      this.hide.i.push(first, first + 1, first + 2);
    }
  }
}

/** The surfaces of the game under the light that falls on the hanging deer. */
class DeerStage {
  /** Where the deer hangs in the game. The surfaces look at these places, so the object is moved, not its points. */
  static readonly foot: Vec = [-.50, -.075, -.52];
  private static readonly sun: Vec = [-.6273, .7110, -.3178];
  // Each lamp: its place and reach, then its colour. Taken from a picture of the game beside the hanging deer.
  private static readonly lamps = [[.20, .365, -.145, 3.5, .115, .134, .160], [-1.12, .91, .43, 5, 3.5, 3.325, 3.045], [.45, .56, .53, 4, .85, .748, .629], [.19, .49, -1.13, 3, 1.52, .676, .236],
    [-1.16, .99, -1.36, 4, .446, .707, 1.24], [-.25, .96, -1.87, 4, 2.2, 2.046, 1.848], [-.24, .445, -.345, 3.5, .111, .091, .071], [-.525, .505, -.185, 4, .38, .353, .304]];
  private readonly shared: Record<string, { value: any }>;
  private readonly made = new Map<string, any>();
  private readonly pictures: any[] = [];

  constructor(files: Files) {
    const T = THREE, cubes = lightCubes(T, files.night), lamps = new Float32Array(128);
    DeerStage.lamps.forEach((l, n) => lamps.set([...l, 2], n * 8));
    const picture = (data: Uint8Array, size: number, repeat: boolean, colour = false) => {
      const t = new T.DataTexture(data, size, size, T.RGBAFormat);
      t.minFilter = colour ? T.LinearMipmapLinearFilter : T.LinearFilter; t.magFilter = T.LinearFilter; t.generateMipmaps = colour;
      if (repeat) t.wrapS = t.wrapT = T.RepeatWrapping;
      if (colour) t.colorSpace = T.SRGBColorSpace;
      t.needsUpdate = true;
      this.pictures.push(t);
      return t;
    };
    const near = new T.DataTexture(new Float32Array([1]), 1, 1, T.RedFormat, T.FloatType); // no shadow falls here
    near.needsUpdate = true;
    this.pictures.push(near, cubes.soft, cubes.sharp);
    const v = (...n: number[]) => ({ value: new T.Vector4(...n) });
    this.shared = {
      f_sunView: { value: new T.Matrix4().set(0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 2, 0, 0, 0, 1) }, // everything lies outside the shadow map
      f_eye: v(0, 0, 0, 1), f_way: v(0, 0, 1, 1), f_toSun: v(...DeerStage.sun, 4.35), f_sun: v(.55, .72, 1, 0), f_tone: v(1.35, 1.14, 1, 1),
      f_depth: v(-1, -.02, DeerStage.lamps.length, 0), f_lamps: { value: lamps }, u_size: { value: new T.Vector2(1, 1) },
      e_shadow: { value: near }, e_dfg: { value: picture(new Uint8Array(files.table), 16, false) }, e_diffuse: { value: cubes.soft }, e_specular: { value: cubes.sharp },
      noise: { value: picture(DeerStage.noise(), 256, true) }, bump: { value: picture(DeerStage.slopes(), 512, true) },
      fiber: { value: picture(new Uint8Array(files.fibre), 512, true, true) }, grain: { value: picture(new Uint8Array(files.grain), 512, true, true) },
    };
  }
  dispose() { for (const m of this.made.values()) m.dispose(); for (const t of this.pictures) t.dispose(); }

  surface(name: 'camp' | 'skin' | 'meat') {
    const made = this.made.get(name);
    if (made) return made;
    const T = THREE, free = (text: string) => text.replace(/^#version 300 es\s*/, '').replace(/layout\(std140\) uniform Frame \{([^}]*)\};/, (_, members: string) => members.replace(/\b(mat4|vec4)\b/g, 'uniform $1') + '\n');
    const material = new T.RawShaderMaterial({
      glslVersion: T.GLSL3, uniforms: this.shared, side: T.DoubleSide,
      vertexShader: `precision highp float; uniform mat4 projectionMatrix, modelViewMatrix;
in vec3 position, normal; in vec2 uv; in vec4 color; out vec3 i_world, i_normal; out vec2 i_uv; out vec4 i_color;
void main() { i_world = position; i_normal = normal; i_uv = uv; i_color = color; gl_Position = projectionMatrix * modelViewMatrix * vec4(position, 1.0); }`,
      // The game tones its whole picture at the end. Here every surface does it on its own.
      fragmentShader: free(surfaceShader(surfaceGlsl[name], true, true)).replace('void main() { e_inputs();', TONED + '\nvoid main() { e_inputs();').replace('o_color = vec4(e_lit(), 1.0);', 'o_color = toned(e_lit());'),
    });
    this.made.set(name, material);
    return material;
  }
  mesh(name: 'camp' | 'skin' | 'meat') {
    const T = THREE, mesh = new T.Mesh(new T.BufferGeometry(), this.surface(name)), eye = new T.Vector3(), { f_eye, f_toSun, f_way, u_size } = this.shared;
    mesh.onBeforeRender = (renderer: any, scene: any, camera: any) => {
      f_eye.value.copy(mesh.worldToLocal(eye.setFromMatrixPosition(camera.matrixWorld))); f_eye.value.w = 1;
      camera.getWorldDirection(eye).negate(); f_way.value.set(eye.x, eye.y, eye.z, 1);
      renderer.getDrawingBufferSize(u_size.value);
      // The sliders of the viewer turn and dim its first lamp. Ours follows.
      const lamp = scene.children.find((o: any) => o.isDirectionalLight);
      const turn = lamp ? Math.atan2(5 * lamp.position.x + 4 * lamp.position.z, 5 * lamp.position.z - 4 * lamp.position.x) : 0, [x, y, z] = DeerStage.sun;
      f_toSun.value.set(x * Math.cos(turn) + z * Math.sin(turn), y, z * Math.cos(turn) - x * Math.sin(turn), 4.35 * (lamp ? lamp.intensity / 2.14 : 1));
      mesh.material.uniformsNeedUpdate = true;
    };
    return mesh;
  }
  static fill(mesh: any, { vertices, colors, indices }: { vertices: Float32Array; colors?: Float32Array; indices: Uint32Array }) {
    const T = THREE, all = new T.InterleavedBuffer(vertices, 8), g = new T.BufferGeometry();
    for (const [name, size, at] of [['position', 3, 0], ['normal', 3, 3], ['uv', 2, 6]] as const) g.setAttribute(name, new T.InterleavedBufferAttribute(all, size, at));
    g.setAttribute('color', new T.BufferAttribute(colors, 4));
    g.setIndex(new T.BufferAttribute(indices, 1));
    mesh.geometry.dispose();
    mesh.geometry = g;
  }

  /** The pictures that MeatScene.Noise and MeatScene.MakeBumps draw. */
  private static noise() {
    const random = new SeededRandom(11), value = Uint8Array.from({ length: 65536 }, () => random.whole()), rgba = new Uint8Array(262144);
    for (let y = 0; y < 256; y++) for (let x = 0; x < 256; x++) rgba.set([value[(y + 239) % 256 * 256 + (x + 37) % 256], value[y * 256 + x], 0, 255], (y * 256 + x) * 4);
    return rgba;
  }
  private static slopes() {
    const n = 512, random = new SeededRandom(23), next = () => random.whole() / 0x7fffffff, height = new Float32Array(n * n), rgba = new Uint8Array(n * n * 4);
    for (let w = 0; w < 90; w++) {
      const a = next() * TAU, k = 12 + 26 * next(), i = Math.round(k * Math.cos(a)), j = Math.round(k * Math.sin(a)), from = next() * TAU;
      const wave = Float32Array.from({ length: n }, (_, t) => Math.sin(TAU * t / n + from));
      for (let y = 0; y < n; y++) for (let x = 0; x < n; x++) height[y * n + x] += wave[i * x + j * y & n - 1];
    }
    for (let k = 0; k < height.length; k++) height[k] = Math.tanh(height[k] / 9);
    const at = (x: number, y: number) => height[(y + n) % n * n + (x + n) % n], rise = (d: number) => Math.min(255, Math.max(0, 127.5 + 127 * 1.6 * d));
    for (let y = 0; y < n; y++) for (let x = 0; x < n; x++) rgba.set([rise(at(x + 1, y) - at(x - 1, y)), rise(at(x, y + 1) - at(x, y - 1)), 0, 255], (y * n + x) * 4);
    return rgba;
  }
}

/** What the viewer lists. The loader at the end of view/deer.js gives the files. */
class DeerModels {
  private static body?: DeerBody;
  constructor(private readonly files: () => Promise<Files>) {}

  private async show(name: string, build: (stage: DeerStage, group: any, view: DeerView) => object | void) {
    const stage = new DeerStage(await this.files()), object = new THREE.Group(), group = new THREE.Group(), [x, y, z] = DeerStage.foot;
    group.position.set(-x, -y, -z);
    object.add(group);
    const more = build(stage, group, new DeerView());
    return { name, object, states: { still: 1 }, labels: { still: '静止' }, ...more, dispose: () => stage.dispose() };
  }
  private static record(part: number, ...state: number[]) { return new Float32Array([DeerView.tag, ...DeerStage.foot, part, ...state]); }
  private static still(stage: DeerStage, group: any, view: DeerView, ...parts: DeerPart[]) {
    for (const part of parts) {
      const mesh = stage.mesh('camp');
      DeerStage.fill(mesh, view.build(DeerModels.record(part)));
      group.add(mesh);
    }
  }
  private static shape(stage: DeerStage, group: any, name: 'skin' | 'meat', s: DeerShape, below = 9) {
    const mesh = stage.mesh(name), low = below * deerSize + DeerStage.foot[1], v: number[] = [], c: number[] = [], i: number[] = [], place = new Map<number, number>();
    for (let k = 0; k < s.i.length; k += 3) if (s.v[s.i[k] * 8 + 1] < low) for (const n of [s.i[k], s.i[k + 1], s.i[k + 2]]) {
      let to = place.get(n);
      if (to === undefined) { place.set(n, to = place.size); for (let j = 0; j < 8; j++) v.push(s.v[n * 8 + j]); for (let j = 0; j < 4; j++) c.push(s.c[n * 4 + j]); }
      i.push(to);
    }
    DeerStage.fill(mesh, { vertices: new Float32Array(v), colors: new Float32Array(c), indices: new Uint32Array(i) });
    group.add(mesh);
    return mesh;
  }
  private static get trunk() { return this.body ??= new DeerBody(DeerStage.foot); }

  /** All of it, with its hide and without. */
  whole = () => this.show('鹿（切る前）', (stage, group, view) => {
    const P = DeerPart, { hide, flesh } = DeerModels.trunk;
    DeerModels.still(stage, group, view, P.Body, P.Tail, P.Loop, P.LoopFar, P.TailCoat, P.TailCoatFar, P.Head, P.Horn, P.Eye, P.HornFar, P.EyeFar, P.Ear, P.EarFar);
    const fur = DeerModels.shape(stage, group, 'skin', hide), meat = DeerModels.shape(stage, group, 'meat', flesh), legs = [0, 1, 2, 3].map(() => stage.mesh('camp'));
    group.add(...legs);
    let last = '';
    return {
      states: { whole: 1, bare: 1 }, labels: { whole: '毛皮つき', bare: '皮なし' },
      pose: ({ state }: Pose) => {
        if (state === last) return;
        last = state;
        const bare = state === 'bare';
        fur.visible = !bare; meat.visible = bare;
        for (const n of [P.Tail, P.TailCoat, P.TailCoatFar]) group.children[n].visible = !bare; // the parts stand in the order of DeerPart
        legs.forEach((leg, n) => DeerStage.fill(leg, view.build(DeerModels.record(P.Leg + n, bare ? 1 : 0, 1, 1, bare ? 1 : 0, 0, -1, 0, 0, 0, 0))));
      },
      gameCamera: (aspect: number) => {
        // The eye of the game while the whole deer is in view.
        const c = new THREE.PerspectiveCamera(31.5, aspect, .02, 60), [x, y, z] = sub([-.4069, .6892, 2.9277], DeerStage.foot);
        c.position.set(x, y, z); c.lookAt(x - .02, y - .03, z - .9994);
        c.updateMatrixWorld();
        return c;
      },
    };
  });
  head = () => this.show('頭', (stage, group, view) => {
    const P = DeerPart;
    DeerModels.still(stage, group, view, P.Head, P.Horn, P.Eye, P.HornFar, P.EyeFar, P.Ear, P.EarFar);
    DeerModels.shape(stage, group, 'skin', DeerModels.trunk.hide, .44);
  });
  private leg(name: string, n: number) {
    return this.show(name, (stage, group, view) => {
      const P = DeerPart, hide = stage.mesh('camp'), flesh = stage.mesh('meat');
      group.add(hide, flesh);
      const states: Record<string, [number, (t: number) => number[]]> = {
        whole: [1, () => [0, 1, 1, 0, 0, -1, 0, 0, 0, 0]],
        peel: [2, t => [t / 2, 1, 1, 1, 0, -1, 0, 0, 0, 0]],
        falls: [.6, t => [1, 1, 1, 1, 0, Math.round(t * 60), 3, 0, 0, 0]],
        bare: [1, () => [1, 1, 1, 1, 0, -1, 0, 0, 0, 0]],
        roast: [4, t => [0, 1, 1, 0, 0, -1, 0, 10 * t / 4, 0, 0]],
        grill: [4, t => [1, 1, 1, 1, 0, -1, 0, .02 + 10 * t / 4, 20 * t / 4, 1]],
      };
      return {
        states: Object.fromEntries(Object.entries(states).map(([k, [seconds]]) => [k, seconds])),
        labels: { whole: '毛皮つき', peel: 'むく', falls: '皮が落ちる', bare: '皮なし', roast: '毛皮ごと焼く', grill: '肉を焼く' },
        pose: ({ state, t }: Pose) => {
          const grill = state === 'grill';
          hide.visible = !grill; flesh.visible = grill;
          DeerStage.fill(grill ? flesh : hide, view.build(DeerModels.record(P.Leg + n, ...states[state][1](t))));
        },
      };
    });
  }
  hind = () => this.leg('後ろ脚', 0);
  fore = () => this.leg('前脚', 2);
  antler = () => this.show('角', (stage, group, view) => DeerModels.still(stage, group, view, DeerPart.Horn));
  eye = () => this.show('目', (stage, group, view) => DeerModels.still(stage, group, view, DeerPart.Eye));
  ear = () => this.show('耳', (stage, group, view) => DeerModels.still(stage, group, view, DeerPart.Ear));
}
