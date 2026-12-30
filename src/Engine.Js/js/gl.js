import {displayUrl} from './network.js';
// Engine.Js (J3): WebGL2 that records commands into a C#-owned ring. The ring is split into one part per GPU frame slot;
// C# hands each frame's part to the engine render thread, which records it with Vulkan while JS writes the next part.
import GL from './glconst.json' with {type: 'json'};
import {OP} from './ops.js';
import {ImageData} from './canvas2d.js';
import {ImageBitmap} from './resources.js';

export function environment({host, ring, partWords, info, width, height, canvas}) {
  const I = new Int32Array(ring), F = new Float32Array(ring), U8 = new Uint8Array(ring);
  const INLINE_MAX = 256 * 1024;
  let base = 0, end = partWords - 64, p = 0, ops = 0, ringBytes = 0, extBytes = 0, syncCalls = 0;
  // packBuffer.packed: its last readPixels, as long as nothing else wrote to it; .mixed: it was bound elsewhere too, where writes are not followed
  let packBuffer = null;
  // three.js's readRenderTargetPixelsAsync never deletes its buffer; a browser frees it with the object, so here too.
  const forgotten = new FinalizationRegistry(n => w1(OP.DELETE_BUFFER, n));
  const unpacked = () => { if (packBuffer) packBuffer.packed = null; };
  const unknown = new Set(), stats = Object.create(null);
  // Uniform locations carry the program's number in 16 bits, so programs have a count of their own.
  let nextId = 1, nextProgram = 1, frameCount = 0;
  const spare = I.length - (globalThis.__spareWords | 0); // JsWebGl2Host: the words written between two frames
  const room = n => { if (p + n > end) flush(); };
  // The part is full mid-frame: C# copies [base, p) out as an earlier segment of this frame.
  function flush() { if (p === base) return; ringBytes += (p - base) * 4; host.overflow(base, p); p = base; }
  // A new frame's ring part. Words written since the last frame (script init, event handlers, dispose) go first.
  function begin(b) { if (p !== base) host.overflow(base, p); base = p = b; end = b + partWords - 64; }
  const u8of = (v, off = 0, len = 0) => {
    if (v instanceof ArrayBuffer) return new Uint8Array(v);
    const es = v.BYTES_PER_ELEMENT || 1;
    const count = len || (v.length - off);
    return new Uint8Array(v.buffer, v.byteOffset + off * es, count * es);
  };
  // A command counts from its last word on (p = q): an argument that throws half way (null for an array) leaves none of it.
  // op + header words + byte payload (inline when small, else passed by reference on a flush)
  function withData(op, header, bytes) {
    ops++;
    const n = bytes ? bytes.length : 0, words = (n + 3) >> 2;
    if (bytes && n > INLINE_MAX) { // copied by C# into this frame's arena now; JS may change the array afterwards
      room(header.length + 4);
      const off = host.big(bytes);
      let q = p; I[q++] = op; for (const h of header) I[q++] = h; I[q++] = -1; I[q++] = off; I[q++] = n; p = q;
      extBytes += n;
      return;
    }
    room(header.length + 2 + words);
    let q = p; I[q++] = op; for (const h of header) I[q++] = h; I[q++] = bytes ? n : -2;
    if (n) { U8.set(bytes, q * 4); q += words; }
    p = q;
  }
  const w1 = (op, a) => { if (p + 2 > end) flush(); ops++; let q = p; I[q++] = op; I[q++] = a; p = q; };
  const w2 = (op, a, b) => { if (p + 3 > end) flush(); ops++; let q = p; I[q++] = op; I[q++] = a; I[q++] = b; p = q; };
  const w3 = (op, a, b, c) => { if (p + 4 > end) flush(); ops++; let q = p; I[q++] = op; I[q++] = a; I[q++] = b; I[q++] = c; p = q; };
  const w4 = (op, a, b, c, d) => { if (p + 5 > end) flush(); ops++; let q = p; I[q++] = op; I[q++] = a; I[q++] = b; I[q++] = c; I[q++] = d; p = q; };
  // A draw is per object: fixed arity, no rest array (J20: wN's array was ~100 B of garbage per draw).
  const w6 = (op, a, b, c, d, e, f) => { if (p + 7 > end) flush(); ops++; let q = p; I[q++] = op; I[q++] = a; I[q++] = b; I[q++] = c; I[q++] = d; I[q++] = e; I[q++] = f; p = q; };
  const wN = (op, ...a) => { room(a.length + 1); ops++; let q = p; I[q++] = op; for (const x of a) I[q++] = x; p = q; };
  const f4 = (op, a, b, c, d) => { if (p + 5 > end) flush(); ops++; let q = p; I[q++] = op; F[q++] = a; F[q++] = b; F[q++] = c; F[q++] = d; p = q; };
  const id = o => (o ? o.id : 0);

  class Obj { constructor(kind) { this.id = nextId++; this.kind = kind; } }
  const store = new Map([[GL.UNPACK_ALIGNMENT, 4], [GL.PACK_ALIGNMENT, 4], [GL.UNPACK_COLORSPACE_CONVERSION_WEBGL, GL.BROWSER_DEFAULT_WEBGL], [GL.UNPACK_FLIP_Y_WEBGL, false], [GL.UNPACK_PREMULTIPLY_ALPHA_WEBGL, false],
    ...[GL.UNPACK_ROW_LENGTH, GL.UNPACK_IMAGE_HEIGHT, GL.UNPACK_SKIP_PIXELS, GL.UNPACK_SKIP_ROWS, GL.UNPACK_SKIP_IMAGES, GL.PACK_ROW_LENGTH, GL.PACK_SKIP_PIXELS, GL.PACK_SKIP_ROWS].map(k => [k, 0])]);
  // What linkProgram gave. With info.parallelLink the program is made on other threads: whoever asks first waits for it, and only
  // then the render thread gets it, so everything that uses a program comes through here.
  function linkInfo(prog) {
    if (prog.ticket) { const ticket = prog.ticket; prog.ticket = 0; linked(prog, host.endLink(ticket)); }
    return prog.info;
  }
  function linked(prog, info) {
    syncCalls++; prog.info = JSON.parse(info); prog.locs = new Map();
    for (const [name, loc] of Object.entries(prog.info.locs)) prog.locs.set(name, {id: loc, name, program: prog});
    w1(OP.LINK_PROGRAM, prog.id);
  }

  const limits = info.params;
  const extensions = {
    EXT_color_buffer_float: {},
    EXT_color_buffer_half_float: {RGBA16F_EXT: GL.RGBA16F, RGB16F_EXT: GL.RGB16F, FRAMEBUFFER_ATTACHMENT_COMPONENT_TYPE_EXT: 0x8211, UNSIGNED_NORMALIZED_EXT: 0x8C17},
    OES_texture_float_linear: {},
    EXT_float_blend: {},
    EXT_texture_filter_anisotropic: {TEXTURE_MAX_ANISOTROPY_EXT: 0x84FE, MAX_TEXTURE_MAX_ANISOTROPY_EXT: 0x84FF},
  };
  if (info.parallelLink) extensions.KHR_parallel_shader_compile = {COMPLETION_STATUS_KHR: 0x91B1};
  // J23: the compressed texture extensions of the device's BC formats (as Chrome on Windows offers them).
  const compressedFamilies = new Set((info.compressed || '').split(',').filter(Boolean));
  const COMPRESSED = {
    s3tc: ['WEBGL_compressed_texture_s3tc', {COMPRESSED_RGB_S3TC_DXT1_EXT: 0x83F0, COMPRESSED_RGBA_S3TC_DXT1_EXT: 0x83F1, COMPRESSED_RGBA_S3TC_DXT3_EXT: 0x83F2, COMPRESSED_RGBA_S3TC_DXT5_EXT: 0x83F3}],
    s3tc_srgb: ['WEBGL_compressed_texture_s3tc_srgb', {COMPRESSED_SRGB_S3TC_DXT1_EXT: 0x8C4C, COMPRESSED_SRGB_ALPHA_S3TC_DXT1_EXT: 0x8C4D, COMPRESSED_SRGB_ALPHA_S3TC_DXT3_EXT: 0x8C4E, COMPRESSED_SRGB_ALPHA_S3TC_DXT5_EXT: 0x8C4F}],
    bptc: ['EXT_texture_compression_bptc', {COMPRESSED_RGBA_BPTC_UNORM_EXT: 0x8E8C, COMPRESSED_SRGB_ALPHA_BPTC_UNORM_EXT: 0x8E8D, COMPRESSED_RGB_BPTC_SIGNED_FLOAT_EXT: 0x8E8E, COMPRESSED_RGB_BPTC_UNSIGNED_FLOAT_EXT: 0x8E8F}],
    rgtc: ['EXT_texture_compression_rgtc', {COMPRESSED_RED_RGTC1_EXT: 0x8DBB, COMPRESSED_SIGNED_RED_RGTC1_EXT: 0x8DBC, COMPRESSED_RED_GREEN_RGTC2_EXT: 0x8DBD, COMPRESSED_SIGNED_RED_GREEN_RGTC2_EXT: 0x8DBE}],
    // Apple GPUs. The names go by block size, in the order of their values.
    astc: ['WEBGL_compressed_texture_astc', Object.fromEntries(['4x4', '5x4', '5x5', '6x5', '6x6', '8x5', '8x6', '8x8', '10x5', '10x6', '10x8', '10x10', '12x10', '12x12'].flatMap((size, i) =>
      [[`COMPRESSED_RGBA_ASTC_${size}_KHR`, 0x93B0 + i], [`COMPRESSED_SRGB8_ALPHA8_ASTC_${size}_KHR`, 0x93D0 + i]]))],
  };
  // ENGINE_compute: GLSL ES 3.10 compute programs with the OpenGL ES 3.1 names (no browser has it; a page asks for the extension
  // and uses WebGPU in a browser). Storage blocks use layout(std430, binding = N) and gl.bindBufferBase(SHADER_STORAGE_BUFFER, N, b).
  extensions.ENGINE_compute = {COMPUTE_SHADER: 0x91B9, SHADER_STORAGE_BUFFER: 0x90D2, dispatchCompute(x, y, z) { w3(OP.DISPATCH, x, y, z); }};
  // ENGINE_motion ('engine/motion'): a framebuffer that also takes the motion of its pixels. frame(framebuffer, texture) starts a
  // frame; texture null ends it. A program is linked once more for it at its first opaque draw there.
  let motionDraw = false, blendOn = false, current = null, object = 0, objectSent = 0; const motionRefused = [];
  if (info.motion) extensions.ENGINE_motion = {
    frame(fb, texture) { fb.motion = !!texture; w2(OP.MOTION_FRAME, id(fb), id(texture)); objectSent = 0; motionDraw = !!drawFramebuffer?.motion; },
    // whose draws come next: the same number in the next frame is the same thing (0: told apart by buffers alone)
    object(number) { object = number; },
    still(on) { w1(OP.MOTION_STILL, on ? 1 : 0); },
    stats: () => ({refused: motionRefused}),
  };
  // ENGINE_upscale ('engine/motion' upscalerOf): AMD FSR 2. One frame: the textures, the numbers of UpscaleFrame, the far matrix.
  if (info.motion) extensions.ENGINE_upscale = {
    link() { host.linkUpscale(); },
    run(color, depth, motion, output, numbers, reset, far) {
      room(29); ops++; let q = p; I[q++] = OP.UPSCALE; I[q++] = id(color); I[q++] = id(depth); I[q++] = id(motion); I[q++] = id(output);
      for (let k = 0; k < 7; k++) F[q++] = numbers[k]; I[q++] = reset ? 1 : 0; for (let k = 0; k < 16; k++) F[q++] = far[k]; p = q;
    },
  };
  function motionProgram() {
    if (object !== objectSent) w1(OP.MOTION_OBJECT, objectSent = object);
    const prog = current; if (!prog || blendOn || prog.motion !== undefined) return;
    const why = host.linkMotion(prog.id, prog.sources[0], prog.sources[1]);
    prog.motion = !why;
    if (why) { motionRefused.push(why); console.warn('ENGINE_MOTION_PROGRAM: program ' + prog.id + ' writes no motion: ' + why); } else w1(OP.MOTION_PROGRAM, prog.id);
  }
  const compressedFormats = [];
  for (const [family, [name, constants]] of Object.entries(COMPRESSED)) {
    if (!compressedFamilies.has(family)) continue;
    extensions[name] = constants; compressedFormats.push(...Object.values(constants));
  }
  if (extensions.WEBGL_compressed_texture_astc) extensions.WEBGL_compressed_texture_astc.getSupportedProfiles = () => ['ldr'];
  const params = new Map([
    [GL.VERSION, 'WebGL 2.0 (engine Vulkan backend J3)'],
    [GL.SHADING_LANGUAGE_VERSION, 'WebGL GLSL ES 3.00'],
    [GL.VENDOR, 'LLMGameEngine'], [GL.RENDERER, 'Engine Vulkan ' + info.device],
    [GL.MAX_TEXTURE_IMAGE_UNITS, limits.MAX_TEXTURE_IMAGE_UNITS],
    [GL.MAX_VERTEX_TEXTURE_IMAGE_UNITS, limits.MAX_VERTEX_TEXTURE_IMAGE_UNITS],
    [GL.MAX_COMBINED_TEXTURE_IMAGE_UNITS, limits.MAX_COMBINED_TEXTURE_IMAGE_UNITS],
    [GL.MAX_TEXTURE_SIZE, limits.MAX_TEXTURE_SIZE], [GL.MAX_CUBE_MAP_TEXTURE_SIZE, limits.MAX_CUBE_MAP_TEXTURE_SIZE],
    [GL.MAX_3D_TEXTURE_SIZE, limits.MAX_3D_TEXTURE_SIZE], [GL.MAX_ARRAY_TEXTURE_LAYERS, limits.MAX_ARRAY_TEXTURE_LAYERS],
    [GL.MAX_RENDERBUFFER_SIZE, limits.MAX_RENDERBUFFER_SIZE],
    [GL.MAX_VERTEX_ATTRIBS, limits.MAX_VERTEX_ATTRIBS],
    [GL.MAX_VERTEX_UNIFORM_VECTORS, limits.MAX_VERTEX_UNIFORM_VECTORS],
    [GL.MAX_FRAGMENT_UNIFORM_VECTORS, limits.MAX_FRAGMENT_UNIFORM_VECTORS],
    [GL.MAX_VARYING_VECTORS, limits.MAX_VARYING_VECTORS],
    [GL.MAX_SAMPLES, limits.MAX_SAMPLES], [GL.MAX_UNIFORM_BLOCK_SIZE, limits.MAX_UNIFORM_BLOCK_SIZE],
    [GL.UNIFORM_BUFFER_OFFSET_ALIGNMENT, limits.UNIFORM_BUFFER_OFFSET_ALIGNMENT], [GL.MAX_UNIFORM_BUFFER_BINDINGS, 24],
    [GL.MAX_DRAW_BUFFERS, limits.MAX_DRAW_BUFFERS], [GL.MAX_COLOR_ATTACHMENTS, limits.MAX_COLOR_ATTACHMENTS],
    [0x84FF, limits.MAX_TEXTURE_MAX_ANISOTROPY_EXT],
    [GL.COMPRESSED_TEXTURE_FORMATS ?? 0x86A3, new Uint32Array(compressedFormats)],
    [GL.IMPLEMENTATION_COLOR_READ_FORMAT, GL.RGBA], [GL.IMPLEMENTATION_COLOR_READ_TYPE, GL.UNSIGNED_BYTE],
  ]);
  let viewport = new Int32Array([0, 0, width, height]), scissor = new Int32Array([0, 0, width, height]);
  let drawFramebuffer = null, readFramebuffer = null;
  // A colour attachment point beyond MAX_COLOR_ATTACHMENTS stops here (WebGL: INVALID_ENUM / INVALID_OPERATION).
  // What checkFramebufferStatus needs to know: what is bound and attached, and whether it has an image.
  let activeUnit = 0, boundRenderbuffer = null; const boundTextures = new Array(32 * 4).fill(null);
  const slotOf = t => t === GL.TEXTURE_2D ? 0 : t === GL.TEXTURE_3D ? 2 : t === GL.TEXTURE_2D_ARRAY ? 3 : 1;
  function given(t) { const o = boundTextures[activeUnit * 4 + slotOf(t)]; if (o) o.given = true; }
  function stored(samples) { if (boundRenderbuffer) { boundRenderbuffer.given = true; boundRenderbuffer.samples = samples; } }
  function attach(t, att, o) {
    const f = t === GL.READ_FRAMEBUFFER ? readFramebuffer : drawFramebuffer; if (!f) return;
    for (const a of att === GL.DEPTH_STENCIL_ATTACHMENT ? [GL.DEPTH_ATTACHMENT, GL.STENCIL_ATTACHMENT] : [att]) if (o) (f.attached ??= new Map()).set(a, o); else f.attached?.delete(a);
  }
  function detach(o) { for (const f of [drawFramebuffer, readFramebuffer]) if (f?.attached) for (const [a, x] of f.attached) if (x === o) f.attached.delete(a); }
  // Levels of detail go as 1/256.
  const lod = (pname, v) => pname === GL.TEXTURE_MIN_LOD || pname === GL.TEXTURE_MAX_LOD ? Math.round(Math.min(1000, Math.max(-1000, v)) * 256) : Math.round(v);
  function attachment(att) {
    const k = att - GL.COLOR_ATTACHMENT0;
    if (k >= limits.MAX_COLOR_ATTACHMENTS && k < 32) throw Error('WEBGL2_COLOR_ATTACHMENT_LIMIT: COLOR_ATTACHMENT' + k + ' (MAX_COLOR_ATTACHMENTS is ' + limits.MAX_COLOR_ATTACHMENTS + ')');
    return att;
  }
  let unpackFlipY = false, unpackPremultiply = false, canvasStencil = false, canvasAntialias = false;
  const refused = new Set();
  // What WebGL reports as an error and does not do: named once, and the page goes on.
  function refuse(what) { if (!refused.has(what)) { refused.add(what); console.warn('WEBGL2_COMMAND_REFUSED: ' + what + ' (WebGL2: an error, the command does nothing)'); } }

  // J20: like a browser's WebGL2RenderingContext.prototype, the constants and methods live on a prototype object and the
  // context holds only its own state. V8 keeps a prototype in fast mode, so three.js's per-object gl.* loads are plain
  // inline-cached loads (a ~750-property literal spread from GL is a dictionary, and a Proxy in front made each load a trap).
  const api = {
    ...GL,
    getContextAttributes: () => ({alpha: true, depth: true, stencil: canvasStencil, antialias: canvasAntialias, premultipliedAlpha: true,
      preserveDrawingBuffer: true, powerPreference: 'default', failIfMajorPerformanceCaveat: false, desynchronized: false}),
    isContextLost: () => false,
    getError: () => 0,
    getExtension(name) { stats['ext:' + name] = extensions[name] ? 'yes' : 'no'; return extensions[name] || null; },
    getSupportedExtensions: () => Object.keys(extensions),
    getParameter(k) {
      if (k === GL.VIEWPORT) return viewport.slice();
      if (k === GL.SCISSOR_BOX) return scissor.slice();
      if (k === GL.DRAW_FRAMEBUFFER_BINDING) return drawFramebuffer;
      if (k === GL.READ_FRAMEBUFFER_BINDING) return readFramebuffer;
      if (k === GL.SAMPLES || k === GL.SAMPLE_BUFFERS) { // of what is drawn into
        const n = drawFramebuffer ? drawFramebuffer.attached?.values().next().value?.samples || 0 : canvasAntialias ? 4 : 0; return k === GL.SAMPLES ? n : n ? 1 : 0;
      }
      if (store.has(k)) return store.get(k);
      if (!params.has(k)) { unknown.add('getParameter:' + k); return 0; }
      return params.get(k);
    },
    getShaderPrecisionFormat: () => ({rangeMin: 127, rangeMax: 127, precision: 23}),
    // objects
    createBuffer() { const o = new Obj('buffer'); w1(OP.CREATE_BUFFER, o.id); return o; },
    deleteBuffer(o) { if (o === packBuffer) packBuffer = null; if (o) w1(OP.DELETE_BUFFER, o.id); },
    bindBuffer(t, o) { if (t === GL.PIXEL_PACK_BUFFER) packBuffer = o; else if (o) o.mixed = true; w2(OP.BIND_BUFFER, t, id(o)); },
    bufferData(t, src, usage, srcOffset = 0, length = 0) {
      if (t === GL.PIXEL_PACK_BUFFER) unpacked();
      if (typeof src === 'number') withData(OP.BUFFER_DATA, [t, src], null);
      else { const b = u8of(src, srcOffset, length); withData(OP.BUFFER_DATA, [t, b.length], b); }
    },
    bufferSubData(t, dst, src, srcOffset = 0, length = 0) { if (t === GL.PIXEL_PACK_BUFFER) unpacked(); const b = u8of(src, srcOffset, length); withData(OP.BUFFER_SUB_DATA, [t, dst], b); },
    copyBufferSubData(rt, wt, src, dst, size) { if (wt === GL.PIXEL_PACK_BUFFER) unpacked(); wN(OP.COPY_BUFFER, rt, wt, src, dst, size); },
    // Synchronous, as readPixels is. Pixels that readPixels put there in a frame the GPU has finished are taken without a wait.
    getBufferSubData(t, src, dst, dstOffset = 0, length = 0) {
      const b = u8of(dst, dstOffset, length), q = t === GL.PIXEL_PACK_BUFFER && packBuffer && !packBuffer.mixed && packBuffer.packed;
      if (q && src >= q.offset && src + b.length <= q.offset + q.size && host.takePacked(q.serial, src - q.offset, b)) return;
      w3(OP.READ_BUFFER_DATA, t, src, b.length); readback(b);
    },
    bindBufferBase(t, index, o) { if (o) o.mixed = true; wN(OP.BIND_BUFFER_RANGE, bufferPoint(t, index), index, id(o), 0, -1); },
    bindBufferRange(t, index, o, offset, size) { if (o) o.mixed = true; wN(OP.BIND_BUFFER_RANGE, bufferPoint(t, index), index, id(o), offset, size); },
    // The commands of a frame finish at most a few frames later: a sync object counts as signalled three frames on.
    fenceSync() { return {frame: frameCount}; },
    deleteSync() {},
    clientWaitSync: s => (frameCount - s.frame >= 3 ? GL.ALREADY_SIGNALED : GL.TIMEOUT_EXPIRED),
    createTexture() { const o = new Obj('texture'); w1(OP.CREATE_TEXTURE, o.id); return o; },
    deleteTexture(o) { if (!o) return; detach(o); const k = boundTextures.indexOf(o); if (k >= 0) for (let i = k; i < boundTextures.length; i++) if (boundTextures[i] === o) boundTextures[i] = null; w1(OP.DELETE_TEXTURE, o.id); },
    bindTexture(t, o) { boundTextures[activeUnit * 4 + slotOf(t)] = o || null; w2(OP.BIND_TEXTURE, t, id(o)); },
    activeTexture(u) { activeUnit = u - GL.TEXTURE0; w1(OP.ACTIVE_TEXTURE, activeUnit); },
    // A sampler object bound to a unit is used instead of the texture's own filters and wrapping.
    createSampler() { return new Obj('sampler'); },
    deleteSampler(o) { if (o) w1(OP.DELETE_SAMPLER, o.id); },
    bindSampler(unit, o) { w2(OP.BIND_SAMPLER, unit, id(o)); },
    samplerParameteri(o, pname, v) { w3(OP.SAMPLER_PARAMETER, o.id, pname, lod(pname, v)); },
    samplerParameterf(o, pname, v) { w3(OP.SAMPLER_PARAMETER, o.id, pname, lod(pname, v)); },
    texParameteri(t, pname, v) { w3(OP.TEX_PARAMETER, t, pname, lod(pname, v)); },
    texParameterf(t, pname, v) { w3(OP.TEX_PARAMETER, t, pname, lod(pname, v)); },
    pixelStorei(pname, v) {
      if (pname === GL.UNPACK_FLIP_Y_WEBGL) unpackFlipY = !!v;
      if (pname === GL.UNPACK_PREMULTIPLY_ALPHA_WEBGL) unpackPremultiply = !!v;
      const flag = pname === GL.UNPACK_FLIP_Y_WEBGL || pname === GL.UNPACK_PREMULTIPLY_ALPHA_WEBGL;
      if (store.has(pname)) store.set(pname, flag ? !!v : +v);
      w2(OP.PIXEL_STORE, pname, +v);
    },
    texStorage2D(t, levels, ifmt, w, h) { given(t); wN(OP.TEX_STORAGE, t, levels, ifmt, w, h, 1); },
    texStorage3D(t, levels, ifmt, w, h, d) { given(t); wN(OP.TEX_STORAGE, t, levels, ifmt, w, h, d); },
    texImage2D(t, level, ifmt, w, h, border, format, type, pixels, srcOffset = 0) {
      given(t);
      if (arguments.length === 6) { // (target, level, internalformat, format, type, source)
        const src = imageSource(border), f = w, ty = h;
        return upload(OP.TEX_IMAGE, [t, level, ifmt, wide(src), high(src), 1, f, ty], src, f, ty);
      }
      if (pixels !== null && !ArrayBuffer.isView(pixels) && !(pixels instanceof ArrayBuffer))
        return upload(OP.TEX_IMAGE, [t, level, ifmt, w, h, 1, format, type], imageSource(pixels), format, type);
      const b = pixels ? u8of(pixels, srcOffset) : null;
      withData(OP.TEX_IMAGE, [t, level, ifmt, w, h, 1, format, type], b);
    },
    texImage3D(t, level, ifmt, w, h, d, border, format, type, pixels, srcOffset = 0) {
      given(t); const b = pixels ? u8of(pixels, srcOffset) : null;
      withData(OP.TEX_IMAGE, [t, level, ifmt, w, h, d, format, type], b);
    },
    texSubImage2D(t, level, x, y, w, h, format, type, pixels, srcOffset = 0) {
      if (arguments.length === 7) { // (target, level, x, y, format, type, source)
        const src = imageSource(format), f = w, ty = h;
        return upload(OP.TEX_SUB_IMAGE, [t, level, x, y, 0, wide(src), high(src), 1, f, ty], src, f, ty);
      }
      if (!ArrayBuffer.isView(pixels) && !(pixels instanceof ArrayBuffer))
        return upload(OP.TEX_SUB_IMAGE, [t, level, x, y, 0, w, h, 1, format, type], imageSource(pixels), format, type);
      withData(OP.TEX_SUB_IMAGE, [t, level, x, y, 0, w, h, 1, format, type], u8of(pixels, srcOffset));
    },
    texSubImage3D(t, level, x, y, z, w, h, d, format, type, pixels, srcOffset = 0) {
      withData(OP.TEX_SUB_IMAGE, [t, level, x, y, z, w, h, d, format, type], u8of(pixels, srcOffset));
    },
    // J23: compressed data (the extensions above), passed as is.
    compressedTexImage2D(t, level, ifmt, w, h, border, data, srcOffset = 0, srcLengthOverride = 0) {
      withData(OP.COMPRESSED_TEX_IMAGE, [t, level, ifmt, w, h, 1], u8of(data, srcOffset, srcLengthOverride));
    },
    compressedTexImage3D(t, level, ifmt, w, h, d, border, data, srcOffset = 0, srcLengthOverride = 0) {
      withData(OP.COMPRESSED_TEX_IMAGE, [t, level, ifmt, w, h, d], u8of(data, srcOffset, srcLengthOverride));
    },
    compressedTexSubImage2D(t, level, x, y, w, h, format, data, srcOffset = 0, srcLengthOverride = 0) {
      withData(OP.COMPRESSED_TEX_SUB_IMAGE, [t, level, x, y, 0, w, h, 1, format], u8of(data, srcOffset, srcLengthOverride));
    },
    compressedTexSubImage3D(t, level, x, y, z, w, h, d, format, data, srcOffset = 0, srcLengthOverride = 0) {
      withData(OP.COMPRESSED_TEX_SUB_IMAGE, [t, level, x, y, z, w, h, d, format], u8of(data, srcOffset, srcLengthOverride));
    },
    // What the read framebuffer shows, into a texture (three.js copyFramebufferToTexture, copyTextureToTexture).
    copyTexSubImage2D(t, level, dx, dy, x, y, w, h) { wN(OP.COPY_TEX_SUB_IMAGE, t, level, dx, dy, 0, x, y, w, h); },
    copyTexSubImage3D(t, level, dx, dy, dz, x, y, w, h) { wN(OP.COPY_TEX_SUB_IMAGE, t, level, dx, dy, dz, x, y, w, h); },
    copyTexImage2D(t, level, ifmt, x, y, w, h) {
      given(t); withData(OP.TEX_IMAGE, [t, level, ifmt, w, h, 1, ifmt === GL.RGB ? GL.RGB : GL.RGBA, GL.UNSIGNED_BYTE], null);
      wN(OP.COPY_TEX_SUB_IMAGE, t, level, 0, 0, 0, x, y, w, h);
    },
    generateMipmap(t) { w1(OP.GENERATE_MIPMAP, t); },
    createFramebuffer() { const o = new Obj('framebuffer'); w1(OP.CREATE_FRAMEBUFFER, o.id); return o; },
    deleteFramebuffer(o) {
      if (!o) return;
      if (o === drawFramebuffer) drawFramebuffer = null; // a bound framebuffer that is deleted leaves the canvas bound
      if (o === readFramebuffer) readFramebuffer = null;
      w1(OP.DELETE_FRAMEBUFFER, o.id);
    },
    bindFramebuffer(t, o) {
      if (t !== GL.READ_FRAMEBUFFER) { drawFramebuffer = o || null; motionDraw = !!o?.motion; }
      if (t !== GL.DRAW_FRAMEBUFFER) readFramebuffer = o || null;
      w2(OP.BIND_FRAMEBUFFER, t, id(o));
    },
    framebufferTexture2D(t, att, tt, tex, level) { attach(t, att, tex); wN(OP.FB_TEXTURE, t, attachment(att), tt, id(tex), level, 0); },
    framebufferTextureLayer(t, att, tex, level, layer) { attach(t, att, tex); wN(OP.FB_TEXTURE, t, attachment(att), 0, id(tex), level, layer); },
    createRenderbuffer() { const o = new Obj('renderbuffer'); w1(OP.CREATE_RENDERBUFFER, o.id); return o; },
    deleteRenderbuffer(o) { if (o) { detach(o); if (boundRenderbuffer === o) boundRenderbuffer = null; } if (o) w1(OP.DELETE_RENDERBUFFER, o.id); },
    bindRenderbuffer(t, o) { boundRenderbuffer = o || null; w2(OP.BIND_RENDERBUFFER, t, id(o)); },
    renderbufferStorage(t, ifmt, w, h) { stored(0); wN(OP.RB_STORAGE, 0, ifmt, w, h); },
    renderbufferStorageMultisample(t, s, ifmt, w, h) { stored(s); wN(OP.RB_STORAGE, s, ifmt, w, h); },
    framebufferRenderbuffer(t, att, rt, rb) { attach(t, att, rb); w3(OP.FB_RENDERBUFFER, t, attachment(att), id(rb)); },
    checkFramebufferStatus(t) {
      const f = t === GL.READ_FRAMEBUFFER ? readFramebuffer : drawFramebuffer; if (!f) return GL.FRAMEBUFFER_COMPLETE;
      const all = f.attached ? [...f.attached.values()] : []; if (!all.length) return GL.FRAMEBUFFER_INCOMPLETE_MISSING_ATTACHMENT;
      if (all.some(o => !o.given)) return GL.FRAMEBUFFER_INCOMPLETE_ATTACHMENT;
      if (all.some(o => (o.samples || 0) !== (all[0].samples || 0))) return GL.FRAMEBUFFER_INCOMPLETE_MULTISAMPLE;
      const d = f.attached.get(GL.DEPTH_ATTACHMENT), s = f.attached.get(GL.STENCIL_ATTACHMENT);
      return d && s && d !== s ? GL.FRAMEBUFFER_UNSUPPORTED : GL.FRAMEBUFFER_COMPLETE;
    },
    // One entry per fragment output: NONE, or (as WebGL2 requires) COLOR_ATTACHMENTi at index i; [BACK] for the canvas.
    drawBuffers(list) {
      let mask = 0;
      if (list.length > limits.MAX_DRAW_BUFFERS) throw Error('WEBGL2_DRAW_BUFFERS_LIMIT: ' + list.length + ' draw buffers (MAX_DRAW_BUFFERS is ' + limits.MAX_DRAW_BUFFERS + ')');
      if (!drawFramebuffer && list.length !== 1) throw Error('WEBGL2_DRAW_BUFFERS_INVALID: the canvas takes [BACK] or [NONE]');
      for (let k = 0; k < list.length; k++) {
        const v = list[k];
        if (v === GL.NONE) continue;
        if (v !== (drawFramebuffer ? GL.COLOR_ATTACHMENT0 + k : GL.BACK))
          throw Error('WEBGL2_DRAW_BUFFERS_INVALID: entry ' + k + ' is 0x' + (+v).toString(16) + (drawFramebuffer ? ' (NONE or COLOR_ATTACHMENT' + k + ' there)' : ' (the canvas takes [BACK] or [NONE])'));
        mask |= 1 << k;
      }
      w1(OP.DRAW_BUFFERS, mask);
    },
    readBuffer(src) {
      const k = src === GL.NONE ? -1 : readFramebuffer ? src - GL.COLOR_ATTACHMENT0 : src === GL.BACK ? 0 : NaN;
      if (!(k >= -1 && k < limits.MAX_COLOR_ATTACHMENTS)) throw Error('WEBGL2_READ_BUFFER_INVALID: 0x' + (+src).toString(16));
      w1(OP.READ_BUFFER, k);
    },
    blitFramebuffer(s0, s1, s2, s3, d0, d1, d2, d3, mask, filter) { wN(OP.BLIT_FRAMEBUFFER, s0, s1, s2, s3, d0, d1, d2, d3, mask, filter); },
    // The contents of these attachments are no longer needed: until they are drawn into again, other targets may use their memory.
    invalidateFramebuffer(t, list) {
      const bound = t === GL.READ_FRAMEBUFFER ? readFramebuffer : drawFramebuffer;
      let colors = 0, rest = 0;
      for (const a of list) {
        if (a === (bound ? GL.DEPTH_ATTACHMENT : GL.DEPTH)) rest |= 1;
        else if (a === (bound ? GL.STENCIL_ATTACHMENT : GL.STENCIL)) rest |= 2;
        // With antialias the canvas draws into a separate renderbuffer. The resolved colour still goes to the display.
        else if (!bound && canvasAntialias && a === GL.COLOR) colors |= 1;
        else if (bound && a === GL.DEPTH_STENCIL_ATTACHMENT) rest |= 3;
        else if (bound && a >= GL.COLOR_ATTACHMENT0 && a < GL.COLOR_ATTACHMENT0 + limits.MAX_COLOR_ATTACHMENTS) colors |= 1 << a - GL.COLOR_ATTACHMENT0;
      }
      if (colors | rest) w3(OP.INVALIDATE_FRAMEBUFFER, t, colors, rest);
    },
    invalidateSubFramebuffer() {}, // a part of an image keeps its memory
    // shaders
    createShader(type) { const o = new Obj('shader'); o.type = type; o.source = ''; return o; },
    shaderSource(s, src) { s.source = src; },
    compileShader() {},
    deleteShader() {},
    getShaderParameter(s, pname) { return pname === GL.SHADER_TYPE ? s.type : pname === GL.DELETE_STATUS ? false : true; },
    getShaderSource: s => s.source,
    createProgram() { 
      if (nextProgram > 0xffff) throw Error('WEBGL2_PROGRAM_LIMIT: 65535 programs were made');
      const o = new Obj('program'); o.id = nextProgram++; o.shaders = []; return o;
    },
    attachShader(prog, s) { prog.shaders.push(s); },
    detachShader(prog, s) { const k = prog.shaders.indexOf(s); if (k >= 0) prog.shaders.splice(k, 1); },
    bindAttribLocation() { unknown.add('bindAttribLocation'); },
    linkProgram(prog) {
      if (prog.deleted) return;
      const cs = prog.shaders.find(s => s.type === extensions.ENGINE_compute.COMPUTE_SHADER);
      const vs = prog.shaders.find(s => s.type === GL.VERTEX_SHADER), fs = prog.shaders.find(s => s.type === GL.FRAGMENT_SHADER);
      if (prog.ticket) linkInfo(prog); // linked again before anybody asked
      prog.sources = cs ? null : [vs.source, fs.source]; prog.motion = undefined; // as linked, also when the shaders are taken off or changed afterwards
      // GLSL -> SPIR-V and reflection in C#: on other threads, or now on this one. The render thread makes what is missing.
      if (info.parallelLink) { prog.ticket = cs ? host.beginLink(prog.id, cs.source) : host.beginLink(prog.id, vs.source, fs.source); if (prog === current) linkInfo(prog); }
      else linked(prog, cs ? host.linkCompute(prog.id, cs.source) : host.link(prog.id, vs.source, fs.source));
    },
    deleteProgram(prog) { if (!prog || prog.deleted) return; if (prog.ticket) linkInfo(prog); prog.deleted = true; w1(OP.DELETE_PROGRAM, prog.id); },
    useProgram(prog) { if (prog && prog.deleted && prog !== current) return; /* INVALID_VALUE */ if (prog && prog.ticket) linkInfo(prog); current = prog; w1(OP.USE_PROGRAM, id(prog)); },
    getProgramParameter(prog, pname) {
      if (pname === 0x91B1 /*COMPLETION_STATUS_KHR*/) return !prog.ticket || host.linkReady(prog.ticket);
      const i = linkInfo(prog);
      if (pname === GL.LINK_STATUS) return i.ok;
      if (pname === GL.ACTIVE_UNIFORMS) return i.uniforms.length;
      if (pname === GL.ACTIVE_UNIFORM_BLOCKS) return i.blocks.length;
      if (pname === GL.ACTIVE_ATTRIBUTES) return i.attribs.length;
      if (pname === GL.VALIDATE_STATUS) return true;
      if (pname === GL.DELETE_STATUS) return false;
      if (pname === GL.ATTACHED_SHADERS) return prog.shaders.length;
      unknown.add('getProgramParameter:' + pname); return 0;
    },
    getProgramInfoLog: prog => linkInfo(prog).log,
    getShaderInfoLog: () => '',
    getActiveUniform(prog, i) { const u = linkInfo(prog).uniforms[i]; return u && {name: u[0], type: u[1], size: u[2]}; },
    getActiveAttrib(prog, i) { const a = linkInfo(prog).attribs[i]; return a && {name: a[0], type: a[1], size: a[2]}; },
    getAttribLocation(prog, name) { const a = linkInfo(prog).attribs.find(x => x[0] === name); return a ? a[3] : -1; },
    getUniformLocation(prog, name) { linkInfo(prog); return prog.locs.get(name) || null; },
    getUniformBlockIndex(prog, name) { const k = linkInfo(prog).blocks.findIndex(b => b[0] === name); return k < 0 ? GL.INVALID_INDEX : k; },
    getActiveUniformBlockName(prog, k) { const b = linkInfo(prog).blocks[k]; return b ? b[0] : null; },
    getActiveUniformBlockParameter(prog, k, pname) { if (pname === GL.UNIFORM_BLOCK_DATA_SIZE) return linkInfo(prog).blocks[k][1]; unknown.add('getActiveUniformBlockParameter:' + pname); return null; },
    // A block the linker dropped has no index: WebGL reports INVALID_VALUE and goes on.
    uniformBlockBinding(prog, k, point) { if (k === GL.INVALID_INDEX || prog.deleted && prog !== current) return; linkInfo(prog); bufferPoint(GL.UNIFORM_BUFFER, point); w3(OP.UNIFORM_BLOCK_BINDING, prog.id, k, point); },
    // vertex arrays
    createVertexArray() { const o = new Obj('vao'); w1(OP.CREATE_VAO, o.id); return o; },
    deleteVertexArray(o) { if (o) w1(OP.DELETE_VAO, o.id); },
    bindVertexArray(o) { w1(OP.BIND_VAO, id(o)); },
    enableVertexAttribArray(i) { w1(OP.ENABLE_VAA, i); },
    disableVertexAttribArray(i) { w1(OP.DISABLE_VAA, i); },
    vertexAttribPointer(i, size, type, norm, stride, off) { wN(OP.VAP, i, size, type, norm ? 1 : 0, stride, off, 0); },
    vertexAttribIPointer(i, size, type, stride, off) { wN(OP.VAP, i, size, type, 0, stride, off, 1); },
    vertexAttribDivisor(i, d) { w2(OP.VA_DIVISOR, i, d); },
    vertexAttrib1f(i, x) { gl.vertexAttrib4f(i, x, 0, 0, 1); },
    vertexAttrib2f(i, x, y) { gl.vertexAttrib4f(i, x, y, 0, 1); },
    vertexAttrib3f(i, x, y, z) { gl.vertexAttrib4f(i, x, y, z, 1); },
    vertexAttrib4f(i, x, y, z, w) { room(6); ops++; let q = p; I[q++] = OP.VERTEX_ATTRIB; I[q++] = i; F[q++] = x; F[q++] = y; F[q++] = z; F[q++] = w; p = q; },
    vertexAttrib1fv(i, v) { gl.vertexAttrib4f(i, v[0], 0, 0, 1); },
    vertexAttrib2fv(i, v) { gl.vertexAttrib4f(i, v[0], v[1], 0, 1); },
    vertexAttrib3fv(i, v) { gl.vertexAttrib4f(i, v[0], v[1], v[2], 1); },
    vertexAttrib4fv(i, v) { gl.vertexAttrib4f(i, v[0], v[1], v[2], v[3]); },
    // fixed-function state
    enable(cap) { if (cap === GL.BLEND) blendOn = true; w1(OP.ENABLE, cap); },
    disable(cap) { if (cap === GL.BLEND) blendOn = false; w1(OP.DISABLE, cap); },
    blendEquation(m) { w2(OP.BLEND_EQUATION, m, m); },
    blendEquationSeparate(a, b) { w2(OP.BLEND_EQUATION, a, b); },
    blendFunc(s, d) { w4(OP.BLEND_FUNC, s, d, s, d); },
    blendFuncSeparate(a, b, c, d) { w4(OP.BLEND_FUNC, a, b, c, d); },
    blendColor(r, g, b, a) { f4(OP.BLEND_COLOR, r, g, b, a); },
    depthFunc(f) { w1(OP.DEPTH_FUNC, f); },
    depthMask(b) { w1(OP.DEPTH_MASK, b ? 1 : 0); },
    colorMask(r, g, b, a) { w1(OP.COLOR_MASK, (r ? 1 : 0) | (g ? 2 : 0) | (b ? 4 : 0) | (a ? 8 : 0)); },
    cullFace(m) { w1(OP.CULL_FACE, m); },
    frontFace(m) { w1(OP.FRONT_FACE, m); },
    polygonOffset(f, u) { room(3); ops++; let q = p; I[q++] = OP.POLYGON_OFFSET; F[q++] = f; F[q++] = u; p = q; },
    lineWidth() {},
    // what (0 function, 1 operations, 2 write mask, 3 the canvas has a stencil buffer), which faces, up to three values
    stencilMask(m) { wN(OP.STENCIL, 2, GL.FRONT_AND_BACK, m, 0, 0); },
    stencilMaskSeparate(face, m) { wN(OP.STENCIL, 2, face, m, 0, 0); },
    stencilFunc(f, ref, m) { wN(OP.STENCIL, 0, GL.FRONT_AND_BACK, f, ref, m); },
    stencilFuncSeparate(face, f, ref, m) { wN(OP.STENCIL, 0, face, f, ref, m); },
    stencilOp(a, b, c) { wN(OP.STENCIL, 1, GL.FRONT_AND_BACK, a, b, c); },
    stencilOpSeparate(face, a, b, c) { wN(OP.STENCIL, 1, face, a, b, c); },
    viewport(x, y, w, h) { viewport = new Int32Array([x, y, w, h]); w4(OP.VIEWPORT, x, y, w, h); },
    scissor(x, y, w, h) { scissor = new Int32Array([x, y, w, h]); w4(OP.SCISSOR, x, y, w, h); },
    clearColor(r, g, b, a) { f4(OP.CLEAR_COLOR, r, g, b, a); },
    clearDepth(d) { room(2); ops++; let q = p; I[q++] = OP.CLEAR_DEPTH; F[q++] = d; p = q; },
    clearStencil(s) { w1(OP.CLEAR_STENCIL, s); },
    clear(bits) { w1(OP.CLEAR, bits); },
    clearBufferfv(kind, k, v, o = 0) { clearBuffer(kind, k, 0, F, v, o); },
    clearBufferiv(kind, k, v, o = 0) { clearBuffer(kind, k, 1, I, v, o); },
    clearBufferuiv(kind, k, v, o = 0) { clearBuffer(kind, k, 2, I, v, o); },
    clearBufferfi(kind, k, depth, stencil) { room(8); ops++; let q = p; I[q++] = OP.CLEAR_BUFFER; I[q++] = kind; I[q++] = k; I[q++] = 0; F[q++] = depth; I[q++] = stencil; q += 2; p = q; },
    // uniforms: loc.id; values copied into the ring
    uniform1f(l, x) { if (!l) return; room(5); ops++; let q = p; I[q++] = OP.UNIFORM_F; I[q++] = l.id; I[q++] = 1; I[q++] = 1; F[q++] = x; p = q; },
    uniform2f(l, x, y) { if (!l) return; room(6); ops++; let q = p; I[q++] = OP.UNIFORM_F; I[q++] = l.id; I[q++] = 2; I[q++] = 1; F[q++] = x; F[q++] = y; p = q; },
    uniform3f(l, x, y, z) { if (!l) return; room(7); ops++; let q = p; I[q++] = OP.UNIFORM_F; I[q++] = l.id; I[q++] = 3; I[q++] = 1; F[q++] = x; F[q++] = y; F[q++] = z; p = q; },
    uniform4f(l, x, y, z, w) { if (!l) return; room(8); ops++; let q = p; I[q++] = OP.UNIFORM_F; I[q++] = l.id; I[q++] = 4; I[q++] = 1; F[q++] = x; F[q++] = y; F[q++] = z; F[q++] = w; p = q; },
    uniform1i(l, x) { if (!l) return; room(5); ops++; let q = p; I[q++] = OP.UNIFORM_I; I[q++] = l.id; I[q++] = 1; I[q++] = 1; I[q++] = x; p = q; },
    uniform2i(l, x, y) { if (!l) return; uvec(OP.UNIFORM_I, l, 2, [x, y]); },
    uniform3i(l, x, y, z) { if (!l) return; uvec(OP.UNIFORM_I, l, 3, [x, y, z]); },
    uniform4i(l, x, y, z, w) { if (!l) return; uvec(OP.UNIFORM_I, l, 4, [x, y, z, w]); },
    uniform1ui(l, x) { if (!l) return; uvec(OP.UNIFORM_I, l, 1, [x]); },
    uniform2ui(l, x, y) { if (!l) return; uvec(OP.UNIFORM_I, l, 2, [x, y]); },
    uniform3ui(l, x, y, z) { if (!l) return; uvec(OP.UNIFORM_I, l, 3, [x, y, z]); },
    uniform4ui(l, x, y, z, w) { if (!l) return; uvec(OP.UNIFORM_I, l, 4, [x, y, z, w]); },
    uniform1fv(l, v, o, n) { if (l) uvec(OP.UNIFORM_F, l, 1, v, o, n); },
    uniform2fv(l, v, o, n) { if (l) uvec(OP.UNIFORM_F, l, 2, v, o, n); },
    uniform3fv(l, v, o, n) { if (l) uvec(OP.UNIFORM_F, l, 3, v, o, n); },
    uniform4fv(l, v, o, n) { if (l) uvec(OP.UNIFORM_F, l, 4, v, o, n); },
    uniform1iv(l, v, o, n) { if (l) uvec(OP.UNIFORM_I, l, 1, v, o, n); },
    uniform2iv(l, v, o, n) { if (l) uvec(OP.UNIFORM_I, l, 2, v, o, n); },
    uniform3iv(l, v, o, n) { if (l) uvec(OP.UNIFORM_I, l, 3, v, o, n); },
    uniform4iv(l, v, o, n) { if (l) uvec(OP.UNIFORM_I, l, 4, v, o, n); },
    uniform1uiv(l, v, o, n) { if (l) uvec(OP.UNIFORM_I, l, 1, v, o, n); },
    uniform2uiv(l, v, o, n) { if (l) uvec(OP.UNIFORM_I, l, 2, v, o, n); },
    uniform3uiv(l, v, o, n) { if (l) uvec(OP.UNIFORM_I, l, 3, v, o, n); },
    uniform4uiv(l, v, o, n) { if (l) uvec(OP.UNIFORM_I, l, 4, v, o, n); },
    uniformMatrix2fv(l, t, v, o, n) { if (l) umat(l, 2, 2, t, v, o, n); },
    uniformMatrix3fv(l, t, v, o, n) { if (l) umat(l, 3, 3, t, v, o, n); },
    uniformMatrix4fv(l, t, v, o, n) { if (l) umat(l, 4, 4, t, v, o, n); },
    // draws
    drawArrays(m, first, count) { if (motionDraw) motionProgram(); w6(OP.DRAW, m, first, count, 0, -1, 1); },
    drawArraysInstanced(m, first, count, inst) { if (motionDraw) motionProgram(); w6(OP.DRAW, m, first, count, 0, -1, inst); },
    drawElements(m, count, type, off) { if (motionDraw) motionProgram(); w6(OP.DRAW, m, off, count, type, 1, 1); },
    drawElementsInstanced(m, count, type, off, inst) { if (motionDraw) motionProgram(); w6(OP.DRAW, m, off, count, type, 1, inst); },
    readPixels(x, y, w, h, format, type, dst, dstOffset = 0) {
      const size = type === GL.UNSIGNED_BYTE ? 4 : type === GL.FLOAT ? 16 : type === GL.HALF_FLOAT ? 8 : 0; // of a pixel; the image must be of that type
      if (format !== GL.RGBA || !size) throw Error('readPixels: only RGBA with UNSIGNED_BYTE, HALF_FLOAT or FLOAT');
      // With a PIXEL_PACK_BUFFER bound dst is an offset in it: a copy on the GPU, nothing waits (WebGL2; three.js readRenderTargetPixelsAsync).
      const pack = typeof dst === 'number';
      if (pack !== !!packBuffer) throw Error(pack ? 'readPixels: an offset needs a buffer bound to PIXEL_PACK_BUFFER' : 'readPixels: a buffer is bound to PIXEL_PACK_BUFFER, so the destination is an offset in it');
      if (pack && (dst < 0 || dst % 4)) throw Error('readPixels: the PIXEL_PACK_BUFFER offset must be a multiple of 4, not ' + dst);
      if (w < 0 || h < 0) return refuse('readPixels of ' + w + 'x' + h);
      if (!w || !h) return;
      const tight = w * size, align = store.get(GL.PACK_ALIGNMENT), row = Math.ceil((store.get(GL.PACK_ROW_LENGTH) || w) * size / align) * align;
      const skip = store.get(GL.PACK_SKIP_ROWS) * row + store.get(GL.PACK_SKIP_PIXELS) * size, padded = h > 1 && row !== tight || skip > 0;
      if (pack) dst += skip;
      let into = null, from = 0;
      if (!pack) {
        into = u8of(dst); from = skip + dstOffset * (dst.BYTES_PER_ELEMENT || 1);
        if (from + row * (h - 1) + tight > into.length) return refuse('readPixels: ' + w + 'x' + h + ' pixels do not fit the array of ' + into.length + ' bytes');
      }
      const serial = pack ? host.packSerial() : 0; if (pack && !packBuffer.followed) { packBuffer.followed = true; forgotten.register(packBuffer, packBuffer.id); }
      if (pack) packBuffer.packed = {serial, offset: dst, size: row * (h - 1) + tight};
      wN(OP.READ_PIXELS, x, y, w, h, type, pack ? dst : -1, serial, pack ? row : tight);
      if (pack) return;
      if (!padded) return readback(into.subarray(from, from + tight * h));
      // The array's own bytes between the rows, and for pixels outside the image, stay.
      const rows = new Uint8Array(tight * h);
      for (let k = 0; k < h; k++) rows.set(into.subarray(from + k * row, from + k * row + tight), k * tight);
      readback(rows);
      for (let k = 0; k < h; k++) into.set(rows.subarray(k * tight, (k + 1) * tight), from + k * row);
    },
    flush() {}, finish() {},
  };
  const wide = s => s.videoWidth ?? s.naturalWidth ?? s.width, high = s => s.videoHeight ?? s.naturalHeight ?? s.height;
  // DOM image sources: a <video> (its picture now), a canvas with a 2D context or a loaded <img> (their pixels, top row first, not premultiplied, as a
  // browser hands them to WebGL; UNPACK_FLIP_Y / UNPACK_PREMULTIPLY_ALPHA then apply as to array data).
  function imageSource(src) {
    if (src instanceof ImageData) return src;
    if (src && typeof src.__pixels === 'function') return src;
    const name = src && src.constructor ? src.constructor.name : typeof src;
    throw Error('tex(Sub)Image2D from ' + name + ' is not in the Engine.Js browser surface (a canvas with a 2D context, an <img>, a <video>, ImageBitmap or ImageData)');
  }
  const sizeless = new WeakSet(); // SVG files that were named
  function upload(op, header, src, format, type) {
    const bitmap = src instanceof ImageBitmap;
    const kind = bitmap ? 'bitmap' : src.localName === 'img' || src.localName === 'video' ? src.localName : 'canvas2d';
    const few = format === GL.RED ? 1 : format === GL.RG ? 2 : 0; // one or two of the four channels: three.js RedFormat, RGFormat
    if (format !== GL.RGBA && !few || type !== GL.UNSIGNED_BYTE) throw Error('tex(Sub)Image2D from ' + (kind === 'img' ? 'an <img>' : kind === 'video' ? 'a <video>' : 'a canvas') + ': only RGBA, RG or RED with UNSIGNED_BYTE in the Engine.Js browser surface');
    if (kind === 'video' && !(src._shown >= 0)) { stats['image:video before its first picture'] = (stats['image:video before its first picture'] || 0) + 1; return; } // as in a browser: nothing is uploaded
    if (kind === 'img' && src._vector && (src._vector.n.w == null || src._vector.n.h == null) && !sizeless.has(src)) { sizeless.add(src); console.warn('JS_SVG_TEXTURE_SIZE: ' + displayUrl(src.src) + ' has no width and height of its own: drawn here at ' + src.naturalWidth + ' x ' + src.naturalHeight + ', but a browser uploads nothing for it (give the <svg> both)'); }
    stats['image:' + kind] = (stats['image:' + kind] || 0) + 1;
    const w = header.at(-5), h = header.at(-4), stride = wide(src), rows = high(src);
    const x = store.get(GL.UNPACK_SKIP_PIXELS), y = store.get(GL.UNPACK_SKIP_ROWS);
    if (![w, h, x, y].every(n => Number.isInteger(n) && n >= 0) || x + w > stride || y + h > rows)
      throw Error('tex(Sub)Image2D: unpack rectangle exceeds the picture');
    let data = src instanceof ImageData ? src.data : src.__pixels();
    if (!ArrayBuffer.isView(data) || data.byteLength < stride * rows * 4)
      throw Error('tex(Sub)Image2D: missing RGBA pixels');
    if (few) {
      if (unpackPremultiply && !bitmap) throw Error('tex(Sub)Image2D: RED and RG from a picture with UNPACK_PREMULTIPLY_ALPHA are not in the Engine.Js browser surface');
      const from = data, n = from.length / 4; data = new Uint8Array(n * few); for (let i = 0; i < n; i++) for (let c = 0; c < few; c++) data[i * few + c] = from[i * 4 + c];

    }
    // TexImageSource supplies the row stride. SKIP_PIXELS and SKIP_ROWS remain
    // active, while the 3D slice skip has no effect on this 2D upload.
    const overrides = [[GL.UNPACK_ALIGNMENT, 1], [GL.UNPACK_ROW_LENGTH, stride], [GL.UNPACK_SKIP_IMAGES, 0]];
    if (unpackFlipY && !bitmap) overrides.push([GL.UNPACK_SKIP_ROWS, rows - h - y]);
    for (const [key, value] of overrides) if (value !== store.get(key)) w2(OP.PIXEL_STORE, key, value);
    // ImageBitmap already has its final orientation and alpha. Scope the overrides to
    // this command, leaving unpack state intact for the following array or DOM image.
    if (bitmap && unpackFlipY) w2(OP.PIXEL_STORE, GL.UNPACK_FLIP_Y_WEBGL, 0);
    if (bitmap && unpackPremultiply) w2(OP.PIXEL_STORE, GL.UNPACK_PREMULTIPLY_ALPHA_WEBGL, 0);
    try { withData(op, header, data); }
    finally {
      if (kind === 'img') src.__uploaded();
      for (const [key, value] of overrides) if (value !== store.get(key)) w2(OP.PIXEL_STORE, key, store.get(key));
      if (bitmap && unpackFlipY) w2(OP.PIXEL_STORE, GL.UNPACK_FLIP_Y_WEBGL, 1);
      if (bitmap && unpackPremultiply) w2(OP.PIXEL_STORE, GL.UNPACK_PREMULTIPLY_ALPHA_WEBGL, 1);
    }
  }
  // Synchronous: C# submits the frame so far to the engine, waits for its fence and copies the bytes; a new ring part follows.
  function readback(bytes) {
    syncCalls++; ringBytes += (p - base) * 4;
    const next = host.readPixels(base, p, bytes);
    base = p; begin(next);
  }
  function bufferPoint(t, index) {
    const n = t === GL.UNIFORM_BUFFER ? 24 : t === 0x90D2 ? 16 : 0;
    if (!(index >= 0 && index < n)) throw Error('WEBGL2_BUFFER_BINDING_POINT: target 0x' + (+t).toString(16) + ' index ' + index + (n ? ' (0..' + (n - 1) + ')' : ' is not in the Engine.WebGL2 surface'));
    return t;
  }
  function clearBuffer(kind, k, type, view, v, o) {
    room(8); ops++; let q = p; I[q++] = OP.CLEAR_BUFFER; I[q++] = kind; I[q++] = k; I[q++] = type;
    for (let c = 0; c < 4; c++) view[q++] = v[o + c] ?? 0;
    p = q;
  }
  // As a browser: values that are no whole number of vectors (INVALID_VALUE) set nothing. Said once for each.
  const refusedCounts = new Set();
  function whole(l, size, v, o, n) {
    const len = n || (v.length - o);
    if (len > 0 && len % size === 0 && o + len <= v.length) return len;
    const what = l.name + ' ' + size + ' ' + len;
    if (!refusedCounts.has(what)) { refusedCounts.add(what); console.warn('WEBGL2_UNIFORM_LENGTH: ' + l.name + ': ' + len + ' numbers from ' + o + ' of ' + v.length + ' are not a whole number of ' + size + ': not set (INVALID_VALUE)'); }
    return 0;
  }
  function uvec(op, l, comps, v, o = 0, n = 0) {
    const len = whole(l, comps, v, o, n); if (!len) return;
    room(4 + len); ops++; let q = p;
    I[q++] = op; I[q++] = l.id; I[q++] = comps; I[q++] = len / comps;
    if (op === OP.UNIFORM_F) { for (let k = 0; k < len; k++) F[q++] = v[o + k]; }
    else { for (let k = 0; k < len; k++) I[q++] = +v[o + k]; }
    p = q;
  }
  function umat(l, c, r, transpose, v, o = 0, n = 0) {
    if (transpose) throw Error('uniformMatrix transpose=true');
    const len = whole(l, c * r, v, o, n); if (!len) return;
    room(5 + len); ops++; let q = p;
    I[q++] = OP.UNIFORM_MAT; I[q++] = l.id; I[q++] = c; I[q++] = r; I[q++] = len / (c * r);
    for (let k = 0; k < len; k++) F[q++] = v[o + k];
    p = q;
  }
  // A name the surface lacks reaches this proxy at the end of the chain (after Object.prototype's names): recorded, undefined.
  Object.setPrototypeOf(api, new Proxy(Object.prototype, {get(t, k, r) {
    if (k in t) return Reflect.get(t, k, r);
    if (typeof k === 'string') unknown.add(k);
    return undefined;
  }}));
  const gl = Object.create(api);
  gl.drawingBufferWidth = width; gl.drawingBufferHeight = height; gl.drawingBufferColorSpace = 'srgb'; gl.canvas = canvas;
  // canvas.width/height: the drawing buffer follows (recreated on the render thread)
  canvas.resizeDrawingBuffer = (w, h) => {
    if (w === gl.drawingBufferWidth && h === gl.drawingBufferHeight) return;
    gl.drawingBufferWidth = w; gl.drawingBufferHeight = h; w2(OP.CANVAS_SIZE, w, h);
  };
  let asked = false;
  const context = attributes => {
    if (!asked) { // the first call makes the context: the canvas as it is now
      for (const name of ['depth', 'premultipliedAlpha']) if (attributes?.[name] === false)
        console.warn('JS_GL_CONTEXT_ATTRIBUTE: ' + name + ' is always true on this backend');
      asked = true; canvasStencil = !!attributes?.stencil;
      gl.viewport(0, 0, gl.drawingBufferWidth, gl.drawingBufferHeight); gl.scissor(0, 0, gl.drawingBufferWidth, gl.drawingBufferHeight);
      if (canvasStencil) wN(OP.STENCIL, 3, 0, 1, 0, 0);
      canvasAntialias = attributes?.antialias !== undefined ? !!attributes.antialias : true; // three.js says false when the page says nothing
      if (canvasAntialias) wN(OP.STENCIL, 4, 0, 4, 0, 0);
    }
    return gl;
  };
  canvas.getContext = (name, attributes) => (name === 'webgl2' ? context(attributes) : null);
  return {
    canvas, gl, begin, context, // context: gl, with the attributes of the page's getContext
    // end of frame: the absolute end of this frame's words in the ring
    endFrame() {
      frameCount++; ringBytes += (p - base) * 4; const last = p;
      if (globalThis.__spareWords) { base = p = spare; end = I.length - 64; } else base = p;
      host.endFrame?.(last);
      return last;
    },
    take() { const r = {ops, ringBytes, extBytes, syncCalls}; ops = ringBytes = extBytes = syncCalls = 0; return r; },
    // The canvas's pixels (RGBA8, bottom row first), whatever framebuffer, buffer or pack state the page left set.
    readCanvas(w, h, bytes) {
      w2(OP.BIND_FRAMEBUFFER, GL.READ_FRAMEBUFFER, 0); wN(OP.READ_PIXELS, 0, 0, w, h, GL.UNSIGNED_BYTE, -1, 0, w * 4); readback(bytes);
      w2(OP.BIND_FRAMEBUFFER, GL.READ_FRAMEBUFFER, id(readFramebuffer));
    },
    unknown: () => [...unknown],
    stats: () => stats,
  };
}
