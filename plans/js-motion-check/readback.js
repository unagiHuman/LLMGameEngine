import * as THREE from 'three/webgpu';
const r = new THREE.WebGPURenderer({forceWebGL: true}); document.body.appendChild(r.domElement); r.setSize(innerWidth, innerHeight); await r.init();
const t = new THREE.RenderTarget(64, 64), scene = new THREE.Scene(), cam = new THREE.OrthographicCamera(-1, 1, 1, -1, 0, 2); scene.background = new THREE.Color(1, 0, 0);
scene.add(new THREE.Mesh(new THREE.PlaneGeometry(1, 1).translate(-0.5, -0.5, -1), new THREE.MeshBasicNodeMaterial({color: 0x00ff00}))); // the lower left quarter
const sum = new THREE.RenderTarget(8, 8), adds = new THREE.Scene(); adds.add(new THREE.Mesh(new THREE.PlaneGeometry(2, 2).translate(0, 0, -1), new THREE.MeshBasicNodeMaterial({color: new THREE.Color().setRGB(10 / 255, 0, 0, THREE.LinearSRGBColorSpace), blending: THREE.AdditiveBlending, transparent: true})));
const gl = r.backend.gl, frame = f => new Promise((ok, no) => requestAnimationFrame(() => { try { ok(f()); } catch (e) { no(e); } })), later = () => new Promise(k => setTimeout(k, 5));
const draw = () => { r.setRenderTarget(t); r.render(scene, cam); r.setRenderTarget(null); r.render(scene, cam); }, add = () => { r.setRenderTarget(sum); r.autoClear = false; r.render(adds, cam); r.autoClear = true; r.setRenderTarget(null); };
const bind1 = q => r.backend.state.bindFramebuffer(gl.READ_FRAMEBUFFER, q && Object.values(r.backend.get(q).framebuffers)[0]), bind = q => { r.backend.state.bindFramebuffer(gl.READ_FRAMEBUFFER, q ? null : Object.values(r.backend.get(t).framebuffers)[0]); bind1(q); };
const direct = (q = t, x = 31, y = 31, w = 2, h = 2) => { const b = new Uint8Array(w * h * 4); bind(q); gl.readPixels(x, y, w, h, gl.RGBA, gl.UNSIGNED_BYTE, b); return b; };
const big = () => { const x = gl.createBuffer(); gl.bindBuffer(gl.COPY_WRITE_BUFFER, x); gl.bufferData(gl.COPY_WRITE_BUFFER, new Uint8Array(400000).fill(7), gl.STATIC_DRAW); return x; };
const tests = {
  in: () => frame(() => { draw(); return direct(); }),
  outbig: async () => { await frame(draw); await later(); big(); return direct(); },
  bigdata: async () => { await frame(draw); await later(); const x = big(); const b = new Uint8Array(4); gl.bindBuffer(gl.COPY_WRITE_BUFFER, x); gl.getBufferSubData(gl.COPY_WRITE_BUFFER, 399996, b); return b; },
  twice: async () => { await frame(() => { r.setRenderTarget(sum); r.setClearColor(0, 0); r.clear(); r.setRenderTarget(null); }); const got = []; for (let i = 0; i < 10; i++) { await frame(add); await new Promise(k => setTimeout(k, 0)); got.push(direct(sum, 1, 1, 1, 1)[0]); } return got; },
  async: async () => { let q; await frame(() => { draw(); q = r.readRenderTargetPixelsAsync(t, 31, 31, 2, 2); q.catch(() => {}); }); return q; },
  asyncout: async () => { await frame(draw); await later(); return r.readRenderTargetPixelsAsync(t, 31, 31, 2, 2); },
};
(async () => { for (let i = 0; i < 5; i++) await frame(draw);
  for (const n in tests) try { console.log('RESULT ' + n + ' ' + Array.from(await tests[n]()).join(',')); } catch (e) { console.log('RESULT ' + n + ' FAILED ' + String(e.message || e).split('\n')[0].slice(0, 170)); }
  console.log('RESULT end'); window.ready = true; (function k() { draw(); requestAnimationFrame(k); })(); })();
