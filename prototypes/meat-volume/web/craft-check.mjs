// Plays the whole making of a fire and of a place to cook with a real mouse, from the first stone until meat cooks.
// Nothing is given or skipped, so a pass means that what lies about in these woods is enough.
//   node craft-check.mjs <address of the page> [woods 1-4] [bow|hand|stone|lens] [pole|tripod|hearth|pit] [folder for pictures]
// Without the last arguments it plays all: every way of every wood, every shape in every wood (sixteen runs, three at once).
import { spawn } from 'node:child_process'; import fs from 'node:fs'; import os from 'node:os'; import path from 'node:path';
import { fileURLToPath } from 'node:url';
const [url, woods, way, shape, pictures] = process.argv.slice(2), sleep = n => new Promise(r => setTimeout(r, n));
const ways = { 1: ['bow', 'hand', 'lens'], 2: ['hand', 'stone', 'lens'], 3: ['bow', 'stone', 'lens'], 4: ['bow', 'hand', 'stone'] }, shapes = ['pole', 'tripod', 'hearth', 'pit'];

if (!woods) {
  const jobs = Object.entries(ways).flatMap(([n, w]) => shapes.map((s, k) => [n, w[k % 3], s]));
  let bad = 0;
  await Promise.all([0, 1, 2].map(async () => {
    for (let job; job = jobs.shift();) await new Promise(done => {
      const run = spawn(process.execPath, [fileURLToPath(import.meta.url), url, ...job], { stdio: ['ignore', 'pipe', 'inherit'] });
      run.stdout.on('data', text => process.stdout.write(text));
      run.on('close', code => { bad += +!!code; done(); });
    });
  }));
  console.log(bad ? `FAIL ${bad} of 16` : 'ok 16');
  process.exit(+!!bad);
}

const chrome = process.env.CHROME ?? '/Applications/Google Chrome.app/Contents/MacOS/Google Chrome', home = fs.mkdtempSync(path.join(os.tmpdir(), 'craft-check-'));
const browser = spawn(chrome, ['--headless=new', '--remote-debugging-port=0', `--user-data-dir=${home}`, '--no-first-run', '--window-size=1280,807', 'about:blank'], { stdio: 'ignore' });
const from = Date.now(), name = `woods ${woods} ${way} ${shape}`;
let ws, stage = 'start', failed = '';
const end = async () => { ws?.close(); browser.kill(); await sleep(600); fs.rmSync(home, { recursive: true, force: true, maxRetries: 5, retryDelay: 300 }); };
setTimeout(async () => { console.log(`FAIL ${name}: too slow at ${stage}`); await end(); process.exit(1); }, 200000).unref();
const need = (ok, what) => { if (!ok) throw Error(`${stage}: ${what}`); };
try {
  let port, page;
  for (let n = 0; n < 80 && !page; n++) {
    await sleep(250);
    try { port ??= fs.readFileSync(path.join(home, 'DevToolsActivePort'), 'utf8').split('\n')[0]; page = (await (await fetch(`http://127.0.0.1:${port}/json`)).json()).find(t => t.type === 'page'); } catch { /* not yet */ }
  }
  ws = new WebSocket(page.webSocketDebuggerUrl);
  await new Promise(r => ws.onopen = r);
  let id = 0; const wait = new Map(), errors = [];
  const call = (method, params = {}) => new Promise(r => { wait.set(++id, r); ws.send(JSON.stringify({ id, method, params })); });
  ws.onmessage = m => {
    const d = JSON.parse(m.data);
    if (d.id) wait.get(d.id)?.(d.result ?? d.error);
    if (d.method === 'Runtime.exceptionThrown') errors.push(d.params.exceptionDetails.exception?.description ?? d.params.exceptionDetails.text);
    if (d.method === 'Runtime.consoleAPICalled' && d.params.type === 'error') errors.push(d.params.args.map(a => a.value ?? a.description).join(' '));
  };
  const ev = async expression => { const r = await call('Runtime.evaluate', { expression, returnByValue: true, awaitPromise: true }); if (r.exceptionDetails) throw Error(r.exceptionDetails.exception?.description); return r.result?.value; };
  await call('Page.enable'); await call('Runtime.enable');
  await call('Emulation.setDeviceMetricsOverride', { width: 1280, height: 720, deviceScaleFactor: 1, mobile: false });
  await call('Page.navigate', { url: `${url}?woods=${woods}` });
  const until = async (what, ms = 15000) => { for (const t = Date.now(); Date.now() - t < ms; await sleep(100)) if (await ev(what)) return true; return false; };
  const picture = async n => { if (pictures) fs.writeFileSync(path.join(pictures, `${woods}-${way}-${shape}-${n}.png`), Buffer.from((await call('Page.captureScreenshot', { format: 'png' })).data, 'base64')); };

  // the hand
  const mouse = (type, [x, y]) => call('Input.dispatchMouseEvent', { type, x, y, button: 'left', buttons: type === 'mouseReleased' ? 0 : 1, clickCount: 1 });
  const at = p => ev(`(()=>{const [x,y]=meatPage.craft.onScreen(${JSON.stringify(p)}),r=document.getElementById('game').getBoundingClientRect();return [r.left+x*r.width,r.top+y*r.height]})()`);
  const drag = async (a, b, n = 8) => { await mouse('mousePressed', a); for (let k = 1; k <= n; k++) { await mouse('mouseMoved', [a[0] + (b[0] - a[0]) * k / n, a[1] + (b[1] - a[1]) * k / n]); await sleep(16); } await mouse('mouseReleased', b); await sleep(120); };
  const thing = key => ev(`(()=>{const t=meatPage.craft.thing('${key}');return [t.at[0]+(t.name==='stalk'?.2:0),t.at[1],t.at[2]]})()`);
  const take = async (key, p) => { need(await ev(`meatPage.craft.thing('${key}').shown`), `${key} does not lie here`); await drag(await at(await thing(key)), await at(p)); };
  const button = text => `[...document.querySelectorAll('button')].find(b=>b.offsetParent&&!b.disabled&&b.textContent.trim().startsWith('${text}'))`;
  const click = async text => {
    need(await until(`!!${button(text)}`, 20000), `no button ${text}; there are ${await ev("[...document.querySelectorAll('button')].filter(b=>b.offsetParent).map(b=>b.textContent.trim()).join('|')")}`);
    const p = await ev(`(()=>{const r=${button(text)}.getBoundingClientRect();return [r.left+r.width/2,r.top+r.height/2]})()`);
    for (const type of ['mousePressed', 'mouseReleased']) { await mouse(type, p); await sleep(80); }
  };
  const step = () => ev('meatPage.craft.fire.step'), fire = k => ev(`meatPage.craft.fire.${k}`);
  const settle = () => sleep(750);
  const rubbing = async (now, path, most = 400) => { await mouse('mousePressed', await at(path(0))); for (let k = 1; k < most && await step() === now; k++) await mouse('mouseMoved', await at(path(k))); await mouse('mouseReleased', await at(path(0))); await settle(); };
  const W = [0, 0, .30];

  stage = 'open'; await click('火を起こす'); need(await until('meatPage.craft.active'), 'the yard stays shut'); await sleep(1300); await picture('open');
  stage = 'hearth';
  for (let n = 0; n < 6; n++) { const a = Math.PI * (2 * n + 1) / 6; await take('stone' + n, [.15 * Math.cos(a), 0, .15 * Math.sin(a)]); }
  await take('leaves', [0, 0, 0]); await sleep(250); await take('twigs0', [0, 0, 0]); await take('twigs1', [0, 0, 0]);
  need(await fire('stones') === 6 && await fire('bed') && await fire('twigs') === 2, 'not all of it came to the hearth');
  stage = 'tinder'; await sleep(300); await take('nest', W); await settle(); await rubbing(1, k => [.06 * Math.cos(k * .5), 0, .30 + .04 * Math.sin(k * .5)]); need(await fire('fluff') >= 1, 'no nest');

  const board = async () => {
    stage = 'board'; await take('halfA', W); await settle();
    for (let k = 0; k < 9 && await step() === 3; k++) await drag(await at([0, .32, .30]), await at([0, .08, .30]));
    await settle(); need(await fire('split') >= 1, 'not split');
    await drag(await at(W), await at([.02, 0, .31])); await settle();
    await rubbing(4, k => [.002, 0, .316 + (k % 2 ? .02 : -.012)]); need(await fire('notch') >= 1, 'no notch');
  };
  if (way === 'bow') {
    stage = 'cord'; await take('twine', W); await settle();
    for (let k = 0; k < 12 && await step() === 2; k++) await drag(await at([-.18, 0, .30]), await at([.18, 0, .30]));
    await settle(); await take('twine', [.32, 0, .405]); need(await fire('strung'), 'the bow has no string');
    await board(); stage = 'bow'; await take('bow', W); await sleep(900); need(await step() === 8, 'the bow does not begin');
    const c = await at([0, .10, .36]), reach = (await at([.15, .10, .36]))[0] - c[0];
    await mouse('mousePressed', c);
    for (const t = Date.now(); Date.now() - t < 30000 && await step() === 8;) await mouse('mouseMoved', [c[0] + reach * Math.sin((Date.now() - t) * .012), c[1]]);
    await mouse('mouseReleased', c);
  } else if (way === 'hand') {
    await board(); stage = 'palms'; await take('stalk', W); await sleep(900); need(await step() === 5, 'the stalk does not begin');
    const [x, top] = await at([0, .30, .30]), low = (await at([0, .06, .30]))[1]; let y = top;
    await mouse('mousePressed', [x, y]);
    for (const t = Date.now(); Date.now() - t < 40000 && await step() === 5; await sleep(8)) {
      const high = await fire('drill.high');
      if (high < .04) for (let k = 0; k < 6; k++) { y -= (low - top) / 6; await mouse('mouseMoved', [x, y]); await sleep(14); }
      else { y = top + (low - top) * (1 - high); await mouse('mouseMoved', [x + 62 * Math.sin((Date.now() - t) * .020), y]); }
    }
    await mouse('mouseReleased', [x, y]);
  } else if (way === 'stone') {
    stage = 'sparks'; await take('flint', W); await sleep(900); need(await step() === 6, 'the flint does not begin');
    for (let n = 0; n < 40 && await step() === 6; n++) { await drag(await at([.03, .17, .30]), await at([.03, .03, .30]), 6); await sleep(150); }
  } else {
    stage = 'lens'; await take('lens', W); await sleep(900); need(await step() === 7, 'the lens does not begin');
    let p = [600, 430]; await mouse('mousePressed', p);
    for (const t = Date.now(); Date.now() - t < 30000 && await step() === 7; await sleep(40)) {
      const high = await fire('sun.high'), x = await fire('sun.x');
      p = [p[0] - Math.max(-5, Math.min(5, x * 200)), p[1] - Math.max(-9, Math.min(9, (.12 - high) * 470))];
      await mouse('mouseMoved', p);
    }
    await mouse('mouseReleased', p);
  }
  await sleep(600); need(await step() === 9, 'no ember'); await picture('ember');
  stage = 'blow'; await drag(await at([0, 0, .325]), await at(await thing('nest'))); await sleep(1900);
  for (const t = Date.now(); Date.now() - t < 30000 && await step() === 10;) { await mouse('mousePressed', [640, 373]); await sleep(1800); await mouse('mouseReleased', [640, 373]); await sleep(900); }
  need(await step() === 11, 'no flame');
  stage = 'fire'; await sleep(800); await take('nest', [0, 0, 0]); await sleep(1200); for (let n = 0; n < 3; n++) await take('wood' + n, [0, 0, 0]);
  need(await until('meatPage.craft.fire.step===13', 25000), 'the fire does not grow'); await sleep(1600); await picture('fire');

  // what stands over it
  const rig = () => ev('meatPage.craft.rig.step'), oven = () => ev('meatPage.craft.oven.step'), built = (who, what) => until(`meatPage.craft.${who}.done==='${what}'`, 4000);
  const bring = async (key, p) => drag(await at(await ev(`(()=>{const p=meatPage.craft.rig.parts.find(p=>p.id==='${key}'),k=(p.from+p.long)/2;return p.at.map((v,i)=>v+p.way[i]*k)})()`)), await at(p), 12);
  const part = key => ev(`meatPage.craft.oven.parts.find(p=>p.id==='${key}').at`);
  const wind = async (p, r) => { const [x, y] = await at(p); await mouse('mousePressed', [x + r, y]); for (let n = 1; n < 170 && await rig() !== 'yard'; n++) { await mouse('mouseMoved', [x + r * Math.cos(n * .35), y + r * Math.sin(n * .35)]); await sleep(8); } await mouse('mouseReleased', [x + r, y]); };
  const pit = [-.245, 0, 0];
  const sweep = async what => {
    const [x, y] = await at(pit), rx = (await at([pit[0] + .10, 0, 0]))[0] - x, ry = (await at([pit[0], 0, .09]))[1] - y;
    await mouse('mousePressed', [x, y]);
    for (let n = 1; n < 500 && await oven() === what; n++) { const r = .35 + .6 * Math.abs(Math.sin(n * .037)); await mouse('mouseMoved', [x + rx * r * Math.cos(n * .33), y + ry * r * Math.sin(n * .33)]); await sleep(8); }
    await mouse('mouseReleased', [x, y]); await sleep(900); need(await oven() !== what, `${what} has no end`);
  };
  stage = shape;
  if (shape === 'pole') {
    for (const [stake, vine, x] of [['stake1', 'vine0', .805], ['stake0', 'vine1', -.805]]) {
      await bring(stake, W); await sleep(900); for (let n = 0; n < 12 && await rig() === 'sharpen'; n++) await drag(await at([.02, 0, .30]), await at([-.19, 0, .30])); await sleep(700);
      await bring(stake, [x, 0, -.2]); await sleep(900); for (let n = 0; n < 12 && await rig() === 'drive'; n++) await drag(await at([x, .55, -.2]), await at([x, .25, -.2]), 7); await sleep(800);
      await bring(vine, [x, 0, -.2]); await sleep(1000); await wind([x, .333, -.2], 77); await sleep(700);
    }
    await bring('bar', [0, 0, -.15]); need(await built('rig', 'pole'), 'no pole');
  } else if (shape === 'tripod') {
    await bring('vine0', [.76, 0, -.08]); await sleep(1100); await wind([.17, .03, .30], 77); await sleep(900);
    await bring('leg1', [0, 0, 0]); await sleep(1200); await drag([640, 396], [1216, 504], 20); need(await built('rig', 'tripod'), 'no tripod');
  } else if (shape === 'hearth') {
    await drag(await at(await part('slab0')), await at([0, .10, 0]), 14); need(await built('oven', 'hearth'), 'no flat stone'); await sleep(1200);
    await drag(await at(await part('slab1')), await at([0, .04, -.22]), 14); await sleep(900); const p = await at([0, .02, -.2]); await drag(p, [p[0], p[1] - 216], 14); need(await until('meatPage.craft.oven.wall>=1', 4000), 'the second stone lies');
  } else {
    await drag(await at(await part('spade')), await at(pit), 14); await sleep(900); await sweep('dig');
    for (let n = 0; n < 12 && await oven() === 'rake'; n++) await drag(await at([.06, 0, .01]), await at([-.26, 0, .01]), 9); need(await built('oven', 'pit'), 'no embers in the pit');
  }
  await sleep(1400); await picture('built');

  // and meat on it
  stage = shape + ', meat';
  if (shape === 'pole') await click('鹿をくくって焼く');
  else {
    await click('肉を取りに行く'); await sleep(2500); await click('鹿を切る'); await sleep(2200); await click('頭に寄る'); await sleep(1800); await click('のこぎり'); await sleep(600);
    const c = [657, 220], ring = a => [c[0] + 50 * Math.cos(a), c[1] + 57 * Math.sin(a)];
    await mouse('mousePressed', ring(0)); for (let n = 1; n <= 30; n++) { await mouse('mouseMoved', ring(n * .2167)); await sleep(16); } await mouse('mouseReleased', ring(0));
    await sleep(300); await click('切る'); await sleep(4500); await drag(c, [833, 280], 25); await sleep(2500); await drag([559, 320], [559, 320], 1); await sleep(900);
    await click({ tripod: '枝に吊るす', hearth: '平たい石で焼く', pit: '穴で蒸し焼き' }[shape]); await sleep(2200);
    if (shape === 'tripod') await click('枝に吊るす'); // the place is offered, this agrees
    if (shape === 'pit') {
      need(await until("meatPage.craft.oven.step==='wrap'", 6000), 'the leaves do not open');
      for (let n = 0; n < 4; n++) { const a = await at(await ev(`meatPage.craft.oven.tip(${n},0)`)), b = await at([pit[0], .02, 0]); await drag(a, [a[0] + (b[0] - a[0]) * 1.25, a[1] + (b[1] - a[1]) * 1.25], 12); if (n === 1) await picture('leaves'); }
      await sleep(500); need(await oven() === 'cover', 'the leaves stay open'); await sweep('cover');
    }
  }
  need(await until(`!!${button('早送り')}||!!${button('掘り出す')}`, 20000), `nothing cooks; ${await ev("[...document.querySelectorAll('button')].filter(b=>b.offsetParent).map(b=>b.textContent.trim()).join('|')+' :: '+document.getElementById('hint').textContent")}`);
  await sleep(1500); await picture('cooks');
  need(!errors.length, errors.slice(0, 3).join('\n'));
  console.log(`ok ${name} ${((Date.now() - from) / 1000).toFixed(0)} s`);
} catch (e) { failed = e.message; console.log(`FAIL ${name}: ${failed}`); }
await end();
process.exit(failed ? 1 : 0);
