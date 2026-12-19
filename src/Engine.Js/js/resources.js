// Engine.Js (J9b): the page's resources. fetch (GET) of file:, data: and blob: URLs, relative to the page; a missing file
// rejects with TypeError 'Failed to fetch' (Chrome's file read) and JS_FETCH_NOT_FOUND on the console; http(s) rejects
// the same way (no network) with JS_FETCH_NETWORK on the console and as the error's cause. Node's Blob, URL.createObjectURL and streaming Response are used as they are
// (three's FileLoader reads body.getReader()). createImageBitmap / ImageBitmap from a Blob, an <img>, a 2D canvas or an
// ImageBitmap (imageOrientation, premultiplyAlpha, colorSpaceConversion as in Chrome). Models that need a wasm or worker
// decoder (DRACO, KTX2, meshopt) stop when fetched, with JS_LOADER_UNSUPPORTED_<name>.
// Never forward a page request to Node's network fetch.
const NativeRequest = globalThis.Request;
const types = new Map(Object.entries({
  glb: 'model/gltf-binary', gltf: 'model/gltf+json', json: 'application/json',
  txt: 'text/plain', html: 'text/html', js: 'text/javascript', css: 'text/css',
  png: 'image/png', jpg: 'image/jpeg', jpeg: 'image/jpeg', bmp: 'image/bmp', gif: 'image/gif', webp: 'image/webp', svg: 'image/svg+xml',
  bin: 'application/octet-stream', obj: 'text/plain', mtl: 'text/plain', hdr: 'application/octet-stream', exr: 'image/x-exr',
  ktx2: 'image/ktx2', wasm: 'application/wasm', mp3: 'audio/mpeg', ogg: 'audio/ogg', wav: 'audio/wav', mp4: 'video/mp4',
  ttf: 'font/ttf', otf: 'font/otf', woff: 'font/woff', woff2: 'font/woff2',
}));

function unsupported(name) {
  const code = 'JS_LOADER_UNSUPPORTED_' + name;
  console.error(code);
  throw Error(code);
}

// Fail before GLTFLoader can silently discard a compressed texture or use a fallback.
function checkModel(bytes, ext) {
  let model;
  try {
    const json = ext === 'glb' ? bytes.subarray(20, 20 + bytes.readUInt32LE(12)) : bytes;
    model = JSON.parse(new TextDecoder().decode(json));
  } catch { return; } // Leave a malformed file to the loader.
  for (const name of model?.extensionsUsed ?? []) {
    if (name === 'KHR_draco_mesh_compression') unsupported('DRACO');
    if (name === 'KHR_texture_basisu') unsupported('KTX2');
    if (name === 'EXT_meshopt_compression' || name === 'KHR_meshopt_compression') unsupported('MESHOPT');
  }
}

export async function resource(url) {
  if (url.protocol === 'blob:') {
    const blob = process.getBuiltinModule('node:buffer').resolveObjectURL(url.href);
    if (!blob) { console.error('JS_FETCH_NOT_FOUND ' + url.href + ' (unknown or revoked object URL)'); throw TypeError('Failed to fetch'); }
    return {bytes: Buffer.from(await blob.arrayBuffer()), type: blob.type};
  }
  if (url.protocol === 'data:') {
    const [, type, base64, body] = /^data:([^,]*?)(;base64)?,(.*)$/is.exec(url.href);
    const raw = body.replace(/%([0-9a-f]{2})/gi, (_, h) => String.fromCharCode(parseInt(h, 16)));
    return {bytes: Buffer.from(raw, base64 ? 'base64' : 'latin1'), type: type || 'text/plain'};
  }
  // No network: http(s) and other schemes reject (a page can catch it), with the name on the console.
  if (url.protocol !== 'file:' || url.host) {
    console.error('JS_FETCH_NETWORK ' + url.href + ' (Engine.Js reads file:, data: and blob: URLs only)');
    throw TypeError('Failed to fetch', {cause: Error('JS_FETCH_NETWORK: ' + url.href)});
  }
  const ext = url.pathname.split('.').pop().toLowerCase();
  if (ext === 'drc') unsupported('DRACO');
  if (ext === 'ktx2') unsupported('KTX2');
  let bytes;
  try { bytes = await process.getBuiltinModule('node:fs').promises.readFile(url); }
  catch (e) {
    if (e.code !== 'ENOENT' && e.code !== 'ENOTDIR') throw e;
    console.error('JS_FETCH_NOT_FOUND ' + url.href);
    throw TypeError('Failed to fetch', {cause: e});
  }
  if (ext === 'glb' || ext === 'gltf') checkModel(bytes, ext);
  return {bytes, type: types.get(ext) || 'application/octet-stream'};
}

export function decodeImage(bytes) {
  const r = globalThis.__host.decodeImage(new Uint8Array(bytes.buffer, bytes.byteOffset, bytes.byteLength));
  if (r.error) throw new DOMException(r.error, 'InvalidStateError');
  return {data: new Uint8Array(r.data), width: r.width, height: r.height};
}

const token = Symbol();
export class ImageBitmap {
  constructor(key, width, height, data, premultiplied) {
    if (key !== token) throw TypeError('Illegal constructor');
    this._w = width; this._h = height; this._data = data; this._premultiplied = premultiplied;
  }
  get width() { return this._w; }
  get height() { return this._h; }
  close() { this._w = this._h = 0; this._data = null; }
  __pixels() {
    if (!this._data) throw new DOMException('ImageBitmap is closed', 'InvalidStateError');
    return this._data;
  }
}

async function createImageBitmap(source, options = {}) {
  if (arguments.length > 2) throw TypeError('createImageBitmap crop is not supported');
  const {imageOrientation = 'from-image', premultiplyAlpha = 'default', colorSpaceConversion = 'default'} = options;
  if (!['none', 'from-image', 'flipY'].includes(imageOrientation) || !['none', 'default', 'premultiply'].includes(premultiplyAlpha)
    || !['none', 'default'].includes(colorSpaceConversion)) throw TypeError('Invalid createImageBitmap option');
  // WIC gives straight RGBA8. For untagged sRGB, conversion to sRGB is the identity.
  let width, height, data, premultiplied = false;
  if (source instanceof Blob) {
    ({width, height, data} = decodeImage(new Uint8Array(await source.arrayBuffer())));
  } else if (source instanceof HTMLImageElement) {
    width = source.naturalWidth; height = source.naturalHeight; data = source.__pixels();
  } else if (source instanceof HTMLCanvasElement && source._kind === '2d') {
    width = source.width; height = source.height; data = source._ctx.data; premultiplied = true;
  } else if (source instanceof ImageBitmap) {
    width = source.width; height = source.height; data = source.__pixels(); premultiplied = source._premultiplied;
  } else throw TypeError('Unsupported createImageBitmap source');
  if (!width || !height) throw new DOMException('Empty bitmap', 'InvalidStateError');
  const output = new Uint8Array(data.length), stride = width * 4, premultiply = premultiplyAlpha !== 'none';
  for (let y = 0; y < height; y++) {
    const src = (imageOrientation === 'flipY' ? height - 1 - y : y) * stride;
    output.set(data.subarray(src, src + stride), y * stride);
  }
  if (premultiplied !== premultiply) {
    for (let i = 0; i < output.length; i += 4) {
      const a = output[i + 3], scale = premultiply ? a / 255 : a ? 255 / a : 0;
      for (let c = i; c < i + 3; c++) output[c] = Math.min(255, Math.round(output[c] * scale));
    }
  }
  return new ImageBitmap(token, width, height, output, premultiply);
}

export function installResources(base) {
  class Request extends NativeRequest {
    constructor(input, init) { super(input instanceof NativeRequest ? input : new URL(input, base), init); }
  }
  async function fetch(input, init) {
    const request = new Request(input, init);
    request.signal.throwIfAborted();
    if (request.method !== 'GET') throw TypeError('Only GET is supported');
    const url = new URL(request.url);
    url.hash = '';
    const {bytes, type} = await resource(url);
    request.signal.throwIfAborted();
    const response = new Response(bytes, {statusText: 'OK', headers: {'content-type': type, 'content-length': String(bytes.length)}});
    Object.defineProperty(response, 'url', {value: url.href});
    return response;
  }
  globalThis.ProgressEvent ??= class ProgressEvent extends Event {
    constructor(type, init) { super(type, init); Object.assign(this, init); }
  };
  Object.assign(globalThis, {Request, fetch, ImageBitmap, createImageBitmap});
}
