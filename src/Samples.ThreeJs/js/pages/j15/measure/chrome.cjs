// J15 Chrome side (run under the GPU lock): the product's src/index.html in a shown Chrome window 1920x1080, DPR 1,
// ANGLE D3D11 (as J4/J6). node chrome.cjs <out.json> "<query>" [capped]   (default uncapped: --disable-gpu-vsync --disable-frame-rate-limit)
const T = require('os').homedir().replaceAll('\\','/')+'/UnityProj/LLMGameEngine/artifacts/threejs-comparison/tools/node_modules/';
const puppeteer = require(T + 'puppeteer-core');
const fs = require('fs'), path = require('path'), {pathToFileURL} = require('url');
const [out, query, capped] = process.argv.slice(2);
const html = process.env.J15_HTML;
const args = ['--use-angle=d3d11', '--force_high_performance_gpu', '--enable-gpu', '--ignore-gpu-blocklist', '--allow-file-access-from-files',
  '--enable-precise-memory-info', '--window-size=1920,1200', '--window-position=0,0', ...(capped ? [] : ['--disable-gpu-vsync', '--disable-frame-rate-limit'])];
(async () => {
  const b = await puppeteer.launch({executablePath: 'C:/Program Files/Google/Chrome/Application/chrome.exe', headless: false,
    userDataDir: path.join(__dirname, '.chrome-profile'), args, defaultViewport: {width: 1920, height: 1080, deviceScaleFactor: 1}});
  const r = {chrome: await b.version(), query, capped: !!capped, errors: []};
  try {
    const p = await b.newPage();
    p.on('pageerror', e => r.errors.push(String(e)));
    p.on('console', m => { if (m.type() === 'error') r.errors.push(m.text()); });
    await p.goto(pathToFileURL(html).href + query, {timeout: 120000});
    let cdp = null;
    if (process.env.PROFILE) {   // a CPU profile of the measured frames (the page sets window.__measuring after the warm frames)
      cdp = await p.target().createCDPSession();
      await cdp.send('Profiler.enable'); await cdp.send('Profiler.setSamplingInterval', {interval: 100});
      await p.waitForFunction(() => window.__measuring === true, {timeout: 600000, polling: 50});
      await cdp.send('Profiler.start');
    }
    await p.waitForFunction(() => window.frameStats !== undefined, {timeout: 600000, polling: 500});
    if (cdp) fs.writeFileSync(process.env.PROFILE, JSON.stringify((await cdp.send('Profiler.stop')).profile));
    r.stats = await p.evaluate(() => window.frameStats);
    r.gpu = await p.evaluate(() => { const gl = document.querySelector('canvas').getContext('webgl2'); const e = gl.getExtension('WEBGL_debug_renderer_info'); return e ? gl.getParameter(e.UNMASKED_RENDERER_WEBGL) : null; });
  } catch (e) { r.errors.push('harness: ' + String(e)); }
  await b.close();
  fs.writeFileSync(out, JSON.stringify(r, null, 1));
  const s = r.stats;
  console.log(path.basename(out), s ? `frame ${s.ms.frame?.median} interval ${s.ms.interval?.median} logic ${s.ms.logic?.median} render ${s.ms.render?.median} gpu ${s.ms.gpu?.median}` : r.errors.join(' | ').slice(0, 300));
})();
