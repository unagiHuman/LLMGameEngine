// J15 measurement (only with ?stats=1; three.js itself is not changed). Splits one frame of the plain game into:
//   logic     the game part of animate() (index.js marks it)
//   umw       scene.updateMatrixWorld (the scene's own method wrapped; renderer.render calls it)
//   project   scene.onBeforeRender -> the render list's finish(): the list init and projectObject (frustum test, list push)
//   sort      the render list's sort()
//   issue     after sort to the end of renderer.render: lights setup, background, renderScene (state, uniforms, draw calls)
//   render    the whole renderer.render; other = render - umw - project - sort - issue (camera update, render state init)
// Query: warm=<frames> (120), frames=<frames> (600), seconds=<cap> (20), count=1 (count WebGL calls; slows the frame).
// GPU time: EXT_disjoint_timer_query_webgl2 around renderer.render when the context offers it.
export async function attach({renderer, scene, camera, kind, N}) {
  const qs = new URLSearchParams(location.search);
  const warm = Number(qs.get('warm') || 120), want = Number(qs.get('frames') || 600), cap = Number(qs.get('seconds') || 20) * 1000;
  const counting = qs.get('count') === '1';
  const now = () => performance.now();
  const rows = [];
  let frame = 0, measuring = false, t0 = 0, started = 0, prevStart = 0;
  let cur = null;

  const list = renderer.renderLists.get(scene, 0);       // the list renderer.render will use (cached per scene and depth)
  const umw = scene.updateMatrixWorld.bind(scene);
  scene.updateMatrixWorld = force => { const a = now(); umw(force); if (cur) cur.umw += now() - a; };
  scene.onBeforeRender = () => { if (cur) cur.projectStart = now(); };
  const finish = list.finish.bind(list), sort = list.sort.bind(list);
  list.finish = () => { finish(); if (cur) cur.projectEnd = now(); };
  list.sort = (a, b) => { const s = now(); sort(a, b); if (cur) { cur.sort += now() - s; cur.sortEnd = now(); } };

  const gl = renderer.getContext();
  const timer = gl.getExtension('EXT_disjoint_timer_query_webgl2');
  const pending = [];
  let query = null;

  // probe=glcost: after the frames, time K calls each of the calls three.js makes per object (CPU side of the WebGL call only)
  let lastProgram = null;
  const useProgram = gl.useProgram.bind(gl);
  gl.useProgram = p => { lastProgram = p; return useProgram(p); };
  function glcost() {
    const K = 20000, m4 = new Float32Array(16), m3 = new Float32Array(9), out = {};
    const loc4 = gl.getUniformLocation(lastProgram, 'modelViewMatrix'), loc3 = gl.getUniformLocation(lastProgram, 'normalMatrix');
    const time = (name, f) => { f(); const a = now(); for (let i = 0; i < K; i++) f(i); out[name] = Math.round((now() - a) / K * 1e6) / 1000; };
    time('uniformMatrix4fv', i => { m4[12] = i; gl.uniformMatrix4fv(loc4, false, m4); });
    time('uniformMatrix3fv', i => { m3[0] = i; gl.uniformMatrix3fv(loc3, false, m3); });
    time('drawElements36', () => gl.drawElements(gl.TRIANGLES, 36, gl.UNSIGNED_SHORT, 0));
    time('emptyLoop', i => { m4[12] = i; });
    return {unit: 'microseconds per call', K, ...out};
  }

  // probe=nogl: during the measured frames the three per-object calls do nothing (the picture is wrong), so "issue" is
  // three.js's own JS without the WebGL calls; the difference to a normal run is the cost of those calls in place.
  if (qs.get('probe') === 'nogl') {
    for (const name of ['uniformMatrix4fv', 'uniformMatrix3fv', 'drawElements']) {
      const f = gl[name].bind(gl);
      gl[name] = (...a) => measuring ? undefined : f(...a);
    }
  }

  const calls = {};
  if (counting) {
    const proto = Object.getPrototypeOf(gl);
    for (const name of Object.getOwnPropertyNames(proto)) {
      const f = gl[name];
      if (typeof f !== 'function' || name === 'getError' || name.startsWith('get') && name !== 'getUniformLocation') continue;
      gl[name] = function (...a) { if (measuring) calls[name] = (calls[name] || 0) + 1; return f.apply(gl, a); };
    }
  }

  // probe=profile&profout=<file> (engine only): a V8 CPU profile of the measured frames through node:inspector
  let profiler = null;
  if (qs.get('probe') === 'profile' && globalThis.process?.versions?.node) {
    const {Session} = await import('node:inspector');
    profiler = new Session(); profiler.connect();
    const post = (m, p) => new Promise((res, rej) => profiler.post(m, p || {}, (e, r) => e ? rej(e) : res(r)));
    profiler.call = post;
    await post('Profiler.enable'); await post('Profiler.setSamplingInterval', {interval: 100});
  }

  const heap = () => globalThis.performance?.memory?.usedJSHeapSize ?? (globalThis.process?.memoryUsage ? process.memoryUsage().heapUsed : NaN);
  let lastHeap = heap(), heapGrowth = 0, heapDrops = 0;

  function pollTimer() {
    if (!timer) return;
    if (gl.getParameter(timer.GPU_DISJOINT_EXT)) { pending.forEach(p => gl.deleteQuery(p.q)); pending.length = 0; return; }
    while (pending.length && gl.getQueryParameter(pending[0].q, gl.QUERY_RESULT_AVAILABLE)) {
      const p = pending.shift();
      p.row.gpu = gl.getQueryParameter(p.q, gl.QUERY_RESULT) / 1e6;
      gl.deleteQuery(p.q);
    }
  }

  return {
    frameStart() {
      const t = now();
      frame++;
      if (frame === warm + 1) { measuring = true; t0 = t; lastHeap = heap(); profiler?.call('Profiler.start'); window.__measuring = true; }
      cur = measuring ? {interval: prevStart ? t - prevStart : NaN, start: t, umw: 0, sort: 0, projectStart: NaN, projectEnd: NaN, sortEnd: NaN} : null;
      prevStart = t;
      pollTimer();
    },
    logicDone() {
      if (!cur) return;
      cur.logicEnd = now();
      if (timer) { query = gl.createQuery(); gl.beginQuery(timer.TIME_ELAPSED_EXT, query); }
    },
    frameEnd() {
      if (!cur) return;
      const end = now();
      if (query) gl.endQuery(timer.TIME_ELAPSED_EXT);
      const info = renderer.info.render;
      const h = heap();
      if (h >= lastHeap) heapGrowth += h - lastHeap; else heapDrops++;
      lastHeap = h;
      const r = cur;
      const sortEnd = Number.isNaN(r.sortEnd) ? r.projectEnd : r.sortEnd;
      const row = {interval: r.interval, logic: r.logicEnd - r.start, umw: r.umw, project: r.projectEnd - r.projectStart, sort: r.sort,
        issue: end - sortEnd, render: end - r.logicEnd, frame: end - r.start, calls: info.calls, triangles: info.triangles, gpu: undefined};
      rows.push(row);
      if (query) { pending.push({q: query, row}); query = null; }
      cur = null;
      if (rows.length >= want || end - t0 > cap) done(end);
    },
  };

  function done(end) {
    measuring = false;
    const pick = k => rows.map(r => r[k]).filter(v => typeof v === 'number' && !Number.isNaN(v));
    const st = a => {
      if (!a.length) return null;
      const s = [...a].sort((x, y) => x - y), p = q => s[Math.min(s.length - 1, Math.floor(q * s.length))];
      const r3 = v => Math.round(v * 1000) / 1000;
      return {median: r3(p(0.5)), p95: r3(p(0.95)), mean: r3(s.reduce((x, y) => x + y, 0) / s.length), n: s.length};
    };
    const out = {kind, N, frames: rows.length, seconds: Math.round(end - t0) / 1000, warm,
      fpsFromIntervals: null, gpuTimer: !!timer, counting,
      ms: Object.fromEntries(['interval', 'logic', 'umw', 'project', 'sort', 'issue', 'render', 'frame', 'gpu'].map(k => [k, st(pick(k))])),
      drawCalls: st(pick('calls')), triangles: st(pick('triangles')),
      jsHeap: {source: globalThis.performance?.memory ? 'performance.memory' : 'process.memoryUsage', growthBytesPerFrame: Math.round(heapGrowth / rows.length), gcDrops: heapDrops},
      glCallsPerFrame: counting ? Object.fromEntries(Object.entries(calls).sort((a, b) => b[1] - a[1]).map(([k, v]) => [k, Math.round(v / rows.length * 10) / 10])) : null,
      ua: navigator.userAgent, size: [innerWidth, innerHeight, devicePixelRatio]};
    if (qs.get('probe') === 'glcost' && lastProgram) out.glcost = glcost();
    // copy cost: what an offload would pay in JS each frame to hand the poses to C# (position, quaternion, scale of each mesh)
    { const meshes = []; scene.traverse(o => { if (o.isMesh) meshes.push(o); });
      const buf = new Float32Array(meshes.length * 10); let best = Infinity;
      for (let k = 0; k < 20; k++) {
        const a = now();
        for (let i = 0, j = 0; i < meshes.length; i++, j += 10) {
          const m = meshes[i], p = m.position, q = m.quaternion, sc = m.scale;
          buf[j] = p.x; buf[j + 1] = p.y; buf[j + 2] = p.z; buf[j + 3] = q.x; buf[j + 4] = q.y; buf[j + 5] = q.z; buf[j + 6] = q.w;
          buf[j + 7] = sc.x; buf[j + 8] = sc.y; buf[j + 9] = sc.z;
        }
        best = Math.min(best, now() - a);
      }
      out.poseCopy = {objects: meshes.length, bestMs: Math.round(best * 1000) / 1000, usPerObject: Math.round(best / meshes.length * 1e6) / 1000}; }
    if (out.ms.interval) out.fpsFromIntervals = Math.round(1000 / out.ms.interval.median * 10) / 10;
    if (profiler) {
      profiler.call('Profiler.stop').then(async r => {
        const fs = await import('node:fs');
        fs.writeFileSync(qs.get('profout'), JSON.stringify(r.profile));
        window.frameStats = out;
      });
      return;
    }
    window.frameStats = out;
    console.log('J15_STATS ' + JSON.stringify(out));
  }
}
