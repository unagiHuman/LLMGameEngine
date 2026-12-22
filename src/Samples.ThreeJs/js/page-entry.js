// Samples.ThreeJs page mode (J4): a game's HTML page and its entry ES module, unchanged, on the engine.
// C# sets __pageConfig {html, url, entry, width, height, realTime}. The HTML becomes a DOM tree (not rendered); the
// entry is imported with Node's resolver, so 'three' comes from the game's own node_modules.
// J9b-2 (j9b-example): entry null runs the page's own scripts as a browser does (engine/scripts.js: import map, module
// scripts with src or inline); preload is a harness module imported first; reportErrors reports an exception in an
// animation frame callback (console.error) and runs the other callbacks, as a browser does.
import {page} from './engine/page.js';
import {environment} from './engine/gl.js';
import {png} from './png.js';
import {pageScripts} from './engine/scripts.js';
const host = globalThis.__host;
const info = JSON.parse(host.info());
const cfg = JSON.parse(globalThis.__pageConfig);
const zlib = process.getBuiltinModule('node:zlib'), fs = process.getBuiltinModule('node:fs'), url = process.getBuiltinModule('node:url');
let env = null;
const pg = page({html: cfg.html, url: cfg.url, width: cfg.width, height: cfg.height, devicePixelRatio: cfg.devicePixelRatio ?? 1, makeGl(canvas, attrs) {
  if (env) throw Error('a second WebGL2 canvas is not in the Engine.Js browser surface');
  env = environment({host, ring: globalThis.__ring, partWords: globalThis.__partWords, info, width: 0, height: 0, canvas});
  // The backend's canvas starts at 300x150: a page that sized its canvas before getContext (WebGPURenderer does) tells it here.
  canvas.resizeDrawingBuffer(canvas.width, canvas.height);
  env.attributes = attrs || {};
  return env.gl;
}});
globalThis.__dom = pg;
// The page's console goes to C# (and to stdout as before).
const logs = [];
for (const level of ['log', 'info', 'warn', 'error']) {
  const prev = console[level].bind(console);
  console[level] = (...a) => { logs.push({level, text: a.map(v => typeof v === 'string' ? v : (v && v.stack) || String(v)).join(' ')}); prev(...a); };
}
globalThis.takeLogs = () => JSON.stringify(logs.splice(0));
globalThis.frame = (t, frame, base) => {
  if (!env) { pg.runAnimationFrame(cfg.realTime ? performance.now() : t); return base; }
  env.begin(base);
  pg.runAnimationFrame(cfg.realTime ? performance.now() : t);
  return env.endFrame();
};
// readPixels of the drawing buffer (the page's canvas) through the command ring, as a PNG.
globalThis.capture = (file, base) => {
  env.begin(base);
  const w = env.gl.drawingBufferWidth, h = env.gl.drawingBufferHeight, px = new Uint8Array(w * h * 4);
  env.gl.readPixels(0, 0, w, h, env.gl.RGBA, env.gl.UNSIGNED_BYTE, px);
  if (file) fs.writeFileSync(file, png(px, w, h, zlib));
  return env.endFrame();
};
// The first canvas with a 2D context, as toDataURL would give it (un-premultiplied RGBA).
globalThis.dumpCanvas2D = file => {
  const c = pg.canvases().concat(globalThis.__canvases2d || []).find(c => c._kind === '2d');
  if (!c) return 'none';
  fs.writeFileSync(file, png(c.__pixels(), c.width, c.height, zlib, false));
  return JSON.stringify({width: c.width, height: c.height, calls: c._ctx.calls});
};
// Evaluate an expression in the page (global scope) and return it as JSON: the checks read DOM values this way.
globalThis.evaluate = src => JSON.stringify((0, eval)(src)) ?? 'undefined';
globalThis.takeStats = () => JSON.stringify(env ? env.take() : {});
globalThis.finish = () => JSON.stringify({node: process.version, unknown: env ? env.unknown() : [], ext: env ? env.stats() : {},
  contextAttributes: env ? env.attributes : null, pageNotes: pg.notes(), title: document.title});
// Canvases made with createElement but never added to the page (the 2D atlas) are kept for dumpCanvas2D.
const make = document.createElement.bind(document);
globalThis.__canvases2d = [];
document.createElement = tag => {
  const e = make(tag);
  if (e.localName === 'canvas') {
    globalThis.__canvases2d.push(e);
    // Diagnostic (--atlas-from): WebGL receives these PNG pixels instead of the 2D canvas's, to split a picture difference by pass.
    if (cfg.atlasFrom) { const own = e.__pixels.bind(e); e.__pixels = () => { const img = readPng(cfg.atlasFrom); if (img.width !== e.width || img.height !== e.height) return own(); return img.data; }; }
  }
  return e;
};
// 8-bit RGBA PNG (no interlace) -> {width, height, data}.
function readPng(file) {
  const buf = fs.readFileSync(file); let o = 8, w = 0, h = 0; const idat = [];
  while (o < buf.length) {
    const len = buf.readUInt32BE(o), type = buf.toString('latin1', o + 4, o + 8), d = buf.subarray(o + 8, o + 8 + len);
    if (type === 'IHDR') { w = d.readUInt32BE(0); h = d.readUInt32BE(4); if (d[8] !== 8 || d[9] !== 6 || d[12] !== 0) throw Error('readPng: only 8-bit RGBA, no interlace'); }
    else if (type === 'IDAT') idat.push(d);
    o += 12 + len;
  }
  const raw = zlib.inflateSync(Buffer.concat(idat)), out = new Uint8Array(w * h * 4), s = w * 4;
  for (let y = 0; y < h; y++) {
    const f = raw[y * (s + 1)], src = y * (s + 1) + 1, dst = y * s;
    for (let x = 0; x < s; x++) {
      const a = x >= 4 ? out[dst + x - 4] : 0, b = y ? out[dst - s + x] : 0, c = x >= 4 && y ? out[dst - s + x - 4] : 0;
      let v = raw[src + x];
      if (f === 1) v += a; else if (f === 2) v += b; else if (f === 3) v += (a + b) >> 1;
      else if (f === 4) { const p = a + b - c, pa = Math.abs(p - a), pb = Math.abs(p - b), pc = Math.abs(p - c); v += pa <= pb && pa <= pc ? a : pb <= pc ? b : c; }
      out[dst + x] = v & 255;
    }
  }
  return {width: w, height: h, data: out};
}
if (cfg.reportErrors) {
  globalThis.__pageError = e => console.error('Uncaught ' + ((e && e.stack) || String(e)));
  process.on?.('unhandledRejection', e => globalThis.__pageError(e));
}
if (cfg.preload) await import(url.pathToFileURL(cfg.preload).href);
if (cfg.entry) await import(url.pathToFileURL(cfg.entry).href);
else await pageScripts(document, cfg.url, 'JS_PAGE').run(u => import(u));
