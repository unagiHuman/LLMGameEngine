import {displayUrl} from './network.js';
// Engine.Js (J9b): the page's resources. fetch (GET) of file:, data: and blob: URLs, relative to the page; a missing file
// rejects with TypeError 'Failed to fetch' (Chrome's file read) and JS_FETCH_NOT_FOUND on the console; http(s) goes to
// network.js. Node's Blob, URL.createObjectURL and streaming Response are used as they are
// (three's FileLoader reads body.getReader()). createImageBitmap / ImageBitmap from a Blob, an <img>, a 2D canvas or an
// ImageBitmap (imageOrientation, premultiplyAlpha, colorSpaceConversion as in Chrome). Models with wasm or worker decoders
// (DRACO, KTX2 / Basis, meshopt) load through the page's Worker and WebAssembly (worker.js, J23).
import {isNetwork, networkFetch} from './network.js';
const NativeRequest = globalThis.Request;
const types = new Map(Object.entries({
  glb: 'model/gltf-binary', gltf: 'model/gltf+json', json: 'application/json',
  txt: 'text/plain', html: 'text/html', js: 'text/javascript', css: 'text/css',
  png: 'image/png', jpg: 'image/jpeg', jpeg: 'image/jpeg', bmp: 'image/bmp', gif: 'image/gif', webp: 'image/webp', svg: 'image/svg+xml',
  bin: 'application/octet-stream', obj: 'text/plain', mtl: 'text/plain', hdr: 'application/octet-stream', exr: 'image/x-exr',
  ktx2: 'image/ktx2', wasm: 'application/wasm', mp3: 'audio/mpeg', ogg: 'audio/ogg', wav: 'audio/wav', mp4: 'video/mp4', m4v: 'video/mp4', mov: 'video/quicktime', webm: 'video/webm', m4a: 'audio/mp4', aac: 'audio/aac',
  ttf: 'font/ttf', otf: 'font/otf', woff: 'font/woff', woff2: 'font/woff2',
}));

/** What the page waits for from files and from its workers (game.js: a module that is still loading keeps the first frame waiting). */
export const loads = {files: 0, workers: 0};
export async function resource(url) {
  if (isNetwork(url)) { const r = await networkFetch(new NativeRequest(url)); if (!r.ok) { console.error('JS_FETCH_NOT_FOUND ' + url.origin + url.pathname + ' (' + r.status + ')'); throw TypeError('Failed to fetch'); } return {bytes: Buffer.from(await r.arrayBuffer()), type: r.headers.get('content-type') ?? 'application/octet-stream'}; } // the first frame does not wait for a server
  loads.files++; try { return await read(url); } finally { loads.files--; } }
async function read(url) {
  if (url.protocol === 'blob:') {
    const blob = process.getBuiltinModule('node:buffer').resolveObjectURL(url.href);
    if (!blob) { console.error('JS_FETCH_NOT_FOUND ' + displayUrl(url) + ' (unknown or revoked object URL)'); throw TypeError('Failed to fetch'); }
    return {bytes: Buffer.from(await blob.arrayBuffer()), type: blob.type};
  }
  if (url.protocol === 'data:') {
    const [, type, base64, body] = /^data:([^,]*?)(;base64)?,(.*)$/is.exec(url.href);
    const raw = body.replace(/%([0-9a-f]{2})/gi, (_, h) => String.fromCharCode(parseInt(h, 16)));
    return {bytes: Buffer.from(raw, base64 ? 'base64' : 'latin1'), type: type || 'text/plain'};
  }
  if (url.protocol !== 'file:' || url.host) {
    console.error('JS_FETCH_NETWORK ' + displayUrl(url) + ' (Engine.Js reads http:, https:, file:, data: and blob: URLs)');
    throw TypeError('Failed to fetch', {cause: Error('JS_FETCH_NETWORK: ' + displayUrl(url))});
  }
  const ext = url.pathname.split('.').pop().toLowerCase();
  let bytes;
  try { bytes = await process.getBuiltinModule('node:fs').promises.readFile(url); }
  catch (e) {
    if (e.code !== 'ENOENT' && e.code !== 'ENOTDIR') throw e;
    console.error('JS_FETCH_NOT_FOUND ' + displayUrl(url));
    throw TypeError('Failed to fetch', {cause: e});
  }
  return {bytes, type: types.get(ext) || 'application/octet-stream'};
}

export function decodeImage(bytes) {
  const r = globalThis.__host.decodeImage(new Uint8Array(bytes.buffer, bytes.byteOffset, bytes.byteLength));
  if (r.error) throw new DOMException(r.error, 'InvalidStateError');
  return {data: r.data, width: r.width, height: r.height};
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
  } else if (source instanceof HTMLVideoElement) {
    width = source.videoWidth; height = source.videoHeight; data = source.__pixels();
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
    const url = new URL(request.url); if (isNetwork(url)) return networkFetch(request);
    if (request.method !== 'GET') throw TypeError('Only GET is supported for ' + url.protocol);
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
