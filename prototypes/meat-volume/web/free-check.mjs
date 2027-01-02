// free-check.mjs <page URL> [pictures folder [case]]: plays the free yard (?free=1) in Chrome with the mouse alone. Nothing tells it
// what to build: a rack, a tripod and a single post with an arm must each carry meat, and weak ones must fall.
// Every case runs in a browser of its own, three at a time. It is no test by a human hand.
import { spawn } from 'node:child_process'; import fs from 'node:fs'; import os from 'node:os'; import path from 'node:path';
const [url, pictures, only] = process.argv.slice(2), sleep = ms => new Promise(r => setTimeout(r, ms)), W = 1280, H = 720;
const chrome = process.env.CHROME ?? '/Applications/Google Chrome.app/Contents/MacOS/Google Chrome';
let bad = 0;
const free = 'meatPage.craft.free', body = id => `${free}.world.bodies.find(b=>b.id==='${id}')`;

async function play(name, work, game = false) {
  const phone = ['lesson', 'slips', 'photoPhone', 'aim'].includes(name);
  const home = fs.mkdtempSync(path.join(os.tmpdir(), 'free-check-')), mark = path.join(home, 'DevToolsActivePort');
  const browser = spawn(chrome, ['--headless=new', '--remote-debugging-port=0', `--user-data-dir=${home}`, '--no-first-run', `--window-size=${W},${H + 87}`, 'about:blank'], { stdio: 'ignore' });
  for (let n = 0; n < 200 && !fs.existsSync(mark); n++) await sleep(150);
  await sleep(300);
  const port = fs.readFileSync(mark, 'utf8').split('\n')[0], target = (await (await fetch(`http://127.0.0.1:${port}/json`, { signal: AbortSignal.timeout(2000) })).json()).find(t => t.type === 'page'), ws = new WebSocket(target.webSocketDebuggerUrl), wait = new Map(), errors = [];
  await new Promise(r => ws.onopen = r);
  let id = 0, no = 0;
  const call = (method, params = {}) => new Promise(r => { wait.set(++id, r); ws.send(JSON.stringify({ id, method, params })); });
  ws.onmessage = m => {
    const d = JSON.parse(m.data);
    if (d.id) wait.get(d.id)?.(d.result ?? d.error);
    if (d.method === 'Runtime.exceptionThrown') errors.push(d.params.exceptionDetails.exception?.description ?? 'error');
    if (d.method === 'Runtime.consoleAPICalled' && d.params.type === 'error') errors.push(d.params.args.map(a => a.value ?? a.description).join(' '));
  };
  const ev = async e => { const r = await call('Runtime.evaluate', { expression: e, returnByValue: true, awaitPromise: true }); if (r.exceptionDetails) throw Error(r.exceptionDetails.exception?.description); return r.result?.value; };
  const mouse = (type, x, y) => call('Input.dispatchMouseEvent', { type, x, y, button: 'left', buttons: type === 'mouseReleased' ? 0 : 1, clickCount: 1 });
  const g = {
    ev, sleep, call,
    look: async () => pictures && fs.writeFileSync(path.join(pictures, `${name}-${++no}.png`), Buffer.from((await call('Page.captureScreenshot', { format: 'png' })).data, 'base64')),
    at: p => ev(`(()=>{const [x,y]=meatPage.craft.onScreen(${JSON.stringify(p)}),r=document.getElementById('game').getBoundingClientRect();return [r.left+x*r.width,r.top+y*r.height]})()`),
    on: (b, s) => ev(`${body(b)}.rod.at(${s})`),
    drag: async (points, steps = 14, up = true) => {
      await mouse('mousePressed', ...points[0]); await sleep(40);
      for (let k = 1; k < points.length; k++) for (let m = 1; m <= steps; m++) { const [a, b] = [points[k - 1], points[k]]; await mouse('mouseMoved', a[0] + (b[0] - a[0]) * m / steps, a[1] + (b[1] - a[1]) * m / steps); await sleep(12); }
      await sleep(60); if (up) { await mouse('mouseReleased', ...points.at(-1)); await sleep(300); }
    },
    /** A stick is raised or swung by the handles that show once it has been touched. */
    take: async (b, s, to) => { if (s && (s > .7 || s < .3)) { const m = await g.at(await g.on(b, .5)); await g.drag([m, m], 1); } return g.drag([await g.at(await g.on(b, s)), await g.at(typeof to === 'string' ? await g.on(...to.split(' ')) : to)], 20); },
    /** Lifts the far end until the stick stands, then sets it down at x, z. */
    stand: async (b, x, z, long) => { const [a, , c] = await g.on(b, 0); await g.take(b, .9, [a, long + .03, c]); await g.take(b, .45, [x, .45 * long, z]); },
    sharpen: async b => { const k = await g.at(await ev(`${free}.tools[0].at`)), p = await g.at(await g.on(b, .20)), q = await g.at(await g.on(b, 0)); await g.drag([k, p, q, p, q, p, q, p, q], 8); },
    drive: async b => { const h = await g.at(await g.on(b, 1)), r = await g.at(await g.on('r0', 0)), up = [h[0], h[1] - 75]; await g.drag([r, up, h, up, [h[0], h[1] + 8], up, [h[0], h[1] + 16], up, [h[0], h[1] + 24], up, [h[0], h[1] + 30]], 5); },
    vine: async (to, turns = 0) => { const t = await ev(`${free}.tools.filter(t=>t.kind==='vine'&&!t.spent).at(-1).at`), c = await g.at(to); await g.drag([await g.at(t), c, ...Array.from({ length: turns * 12 }, (_, k) => [c[0] + 36 * Math.cos(k * .55), c[1] + 36 * Math.sin(k * .55)])], turns ? 4 : 14); },
    cross: () => ev(`${free}.spots().find(s=>s.at[1]>.15&&!${free}.world.lashed(s.a,s.b))?.at`),
    hang: async (meat, b, s) => { await g.vine(await g.on(meat, 0)); await g.take(meat, 0, `${b} ${s}`); },
    /** The same with a finger; `points` in pixels. `second`: how a second finger moves while the first one holds. */
    touch: async (points, steps = 14, hold = 0, second, shot) => {
      const send = (type, ...all) => call('Input.dispatchTouchEvent', { type, touchPoints: all.map(([x, y], id) => ({ x, y, id })) });
      await send('touchStart', points[0]); await sleep(60);
      for (let k = 1; k < points.length; k++) for (let m = 1; m <= steps; m++) { const [a, b] = [points[k - 1], points[k]]; await send('touchMove', [a[0] + (b[0] - a[0]) * m / steps, a[1] + (b[1] - a[1]) * m / steps]); await sleep(14); }
      await sleep(hold);
      if (second) { const p = points.at(-1), q = [p[0] - 160, p[1]]; await send('touchStart', p, q); for (let m = 1; m <= 14; m++) { await send('touchMove', p, [q[0] + second[0] * m / 14, q[1] + second[1] * m / 14]); await sleep(16); } await g.look(); }
      if (shot) await g.look();
      await send('touchEnd'); await sleep(250);
    },
    /** What the lesson asks for now, its path in pixels of the page. */
    lesson: () => ev(`(()=>{const u=meatPage.craft.guide,l=u.lesson(),r=document.getElementById('craft').getBoundingClientRect(),k=r.width/1920;return l&&{no:l.no,move:l.move,text:l.text,path:l.path.map(v=>{const q=u.place(v);return [r.left+q.x*k,r.top+q.y*k]})}})()`),
    up: b => ev(`(()=>{const b=${body(b)};return !!b.string&&b.grains[0].x[1]>.10})()`),
    words: () => ev("[...document.querySelectorAll('button')].filter(b=>b.offsetParent).map(b=>b.textContent.trim()).join('|')"),
    button: async text => ev(`(()=>{const b=[...document.querySelectorAll('button')].find(b=>b.offsetParent&&!b.disabled&&b.textContent.trim().startsWith('${text}'));if(!b)return;const r=b.getBoundingClientRect();return [r.left+r.width/2,r.top+r.height/2]})()`),
    click: async (text, rest = 100) => {
      for (let n = 0; n < 150 && !(await g.button(text)); n++) await sleep(100);
      await sleep(rest); const p = await g.button(text); if (!p) throw Error(`no button ${text}; there are ${await g.words()}`);
      await mouse('mousePressed', ...p); await sleep(80); await mouse('mouseReleased', ...p); await sleep(80);
    },
    /** Saws the head off the deer on the tree and lays it on the rock. */
    head: async () => {
      await g.click('肉を取りに行く'); await sleep(2500); await g.click('鹿を切る'); await sleep(2200); await g.click('頭に寄る'); await sleep(1800); await g.click('のこぎり'); await sleep(600);
      const c = [657, 220]; await g.drag(Array.from({ length: 31 }, (_, n) => [c[0] + 50 * Math.cos(n * .2167), c[1] + 57 * Math.sin(n * .2167)]), 1);
      await g.click('切る'); await sleep(4500); await g.drag([c, [833, 280]], 25); await sleep(2500); await g.drag([[559, 320], [559, 320]], 1); await sleep(900);
    },
    say: () => ev(`(()=>{const f=${free},w=f.world;return w.bodies.filter(b=>b.kind!=='stone').map(b=>b.id+' '+b.grains.slice(0,2).map(g=>g.x.map(v=>v.toFixed(2))).join('>')+(b.plant?' in '+b.plant.depth.toFixed(3):'')+(b.string?' hangs':'')).join('; ')+' ties '+w.lashes.map(l=>l.wraps)+' left '+f.left?.id})()`),
  };
  try {
    await call('Page.enable'); await call('Runtime.enable');
    if (phone) { await call('Emulation.setTouchEmulationEnabled', { enabled: true }); await call('Emulation.setDeviceMetricsOverride', { width: 844, height: 390, deviceScaleFactor: 2, mobile: true }); } await call('Page.navigate', { url: name === 'choice' ? url : url + (url.includes('?') ? '&' : '?') + 'free=1' + (game ? '' : '&sample=1') });
    for (let n = 0; n < 300 && !(await ev('window.meatPage?.began||0')); n++) await sleep(100);
    if (name !== 'choice' && name !== 'photo') { await g.click('火を起こす', 900); await sleep(1500); }
    const say = await work(g);
    const ok = say === true && !errors.length;
    console.log(ok ? 'ok  ' : 'FAIL', name, ok ? '' : `${say === true ? '' : say} ${errors.slice(0, 2).join(' | ')} :: ${await g.say()}`);
    if (!ok) bad++;
  } catch (e) { bad++; console.log('FAIL', name, e.message); }
  ws.close(); browser.kill(); await sleep(600); fs.rmSync(home, { recursive: true, force: true, maxRetries: 5, retryDelay: 300 });
}

const cases = {
  rack: async g => { await g.stand('f0', .34, 0, .43); await g.stand('f1', -.34, 0, .43); await g.look(); await g.take('s0', .5, [0, .46, 0]); await g.look(); await g.hang('m1', 's0', .5); await sleep(2500); await g.look(); return await g.up('m1') || 'the rack did not carry the meat'; },
  tripod: async g => {
    await g.stand('s2', -.24, .16, .76); await g.take('s2', .92, [0, .68, 0]); await g.stand('s3', .24, .16, .76); await g.take('s3', .92, 's2 .95'); await g.look(); await g.vine(await g.cross(), 2);
    await g.stand('s4', 0, -.28, .76); await g.take('s4', .92, 's2 .93'); for (let n = 0; n < 2; n++) { const c = await g.cross(); if (c) await g.vine(c, 2); }
    await g.look(); await g.hang('m1', 's2', .86); await sleep(2500); await g.look(); return await g.up('m1') || 'the tripod did not carry the meat';
  },
  arm: async g => { await g.sharpen('s2'); await g.stand('s2', .22, 0, .76); await g.drive('s2'); await g.drive('s2'); await g.look(); await g.take('s5', .4, 's2 .72'); await g.look(); await g.vine(await g.cross(), 5); await g.look(); await g.hang('m0', 's5', .1); await sleep(2500); await g.look(); return await g.up('m0') || 'the arm did not carry the meat'; },
  weakArm: async g => { await g.stand('s2', .22, 0, .76); await g.take('s5', .4, 's2 .72'); await g.vine(await g.cross()); await g.hang('m1', 's5', .1); await sleep(3000); await g.look(); return !await g.up('m1') || 'a blunt post with a loose arm carried the heaviest cut'; },
  twoLegs: async g => { await g.take('s2', .9, [-.5, .5, -.1]); await sleep(1500); const [, y] = await g.on('s2', .9); await g.take('s3', .5, [-.3, 0, .2]); return y > .03 || 'a stick that was raised did not stay up'; },
  skewerAndCut: async g => {
    const home = await g.at(await g.ev(`${free}.tools[0].at`)); await g.sharpen('s5'); await g.look(); const before = await g.ev(`${free}.world.bodies.length`), k = await g.at(await g.ev(`${free}.tools[0].at`)), c = await g.at(await g.on('s6', .5)), aside = [c[0] + 10, c[1] - 70];
    await g.drag([k, [k[0], k[1] - 90], aside, ...Array.from({ length: 15 }, (_, n) => [c[0] + 2, c[1] + (n % 2 ? 24 : -24)]), aside, home], 8); await g.look();
    const after = await g.ev(`${free}.world.bodies.length`); if (after !== before + 1) return 'the knife did not cut the stick through';
    // The point that was whittled carries a cut without any vine.
    const tip = await g.ev(`${free}.world.bodies.find(b=>b.sharp[0]>.9)?.id`); if (!tip) return 'the knife made no point';
    await g.take(tip, .1, [.68, .50, -.36]); await g.take('m2', 0, `${tip} .03`); await sleep(600); await g.look(); return await g.ev(`!!${body('m2')}.string`) || 'the point did not hold the meat';
  },
};
const games = {
  // The stand and the deer together: what was built carries a real cut, and that cooks.
  deer: async g => {
    await g.stand('f0', .34, 0, .43); await g.stand('f1', -.34, 0, .43); await g.take('s0', .5, [0, .46, 0]); await g.head(); await g.look();
    await g.click('組んだ台に掛ける'); await sleep(1800); await g.look();
    await g.take('cut', 0, 's0 .5'); await sleep(900); await g.look(); console.log('     weight:', await g.ev("window.meatPage.craft.free.game.body.mass.toFixed(2)")); if (!await g.up('cut')) return 'the cut does not hang';
    const [x, y, z] = await g.on('cut', 0); await g.take('cut', 0, [x, Math.max(.16, y - .12), z]); await sleep(1200); await g.look();
    if (!await g.up('cut')) return 'the stand fell under the cut';
    await g.click('この台で焼く'); await sleep(3000); await g.look(); await sleep(6000); await g.look(); console.log('     after hanging:', await g.words(), '|', await g.say());
    if (!await g.button('早送り')) return `nothing cooks; ${await g.words()}`;
    await g.click('早送り'); await sleep(9000); await g.look(); console.log('     after a while:', await g.words());
    const meat = await g.at(await g.on('cut', 0)), plate = await g.at([-.50, .18, .24]);
    await g.drag([meat, [(meat[0] + plate[0]) / 2, meat[1] - 40], plate], 25); await sleep(2500); await g.look(); console.log('     taken off:', await g.words());
    if (await g.ev('!!window.meatPage.craft.free.game')) return 'the cut did not come off the stand';
    await g.click('岩へ'); await sleep(2500); await g.look();
    for (const [x, y] of [[420, 320], [470, 320], [370, 320], [420, 360], [520, 300], [320, 340]]) { if (await g.button('皿にのせる')) break; await g.drag([[x, y], [x, y]], 1); await sleep(700); }
    await g.click('皿にのせる'); await sleep(3500); await g.look(); console.log('     on the plate:', await g.words());
    if (!await g.button('これで完成')) return 'the plate cannot be served';
    return true;
  },
  // A post is taken away: bar and cut come down, and the game's cut lies where it fell.
  falls: async g => {
    await g.stand('f0', .34, 0, .43); await g.stand('f1', -.34, 0, .43); await g.take('s0', .5, [0, .46, 0]); await g.head();
    await g.click('組んだ台に掛ける'); await sleep(1800); await g.take('cut', 0, 's0 .5'); await sleep(700); if (!await g.up('cut')) return 'the cut does not hang';
    await g.take('f0', .8, [.75, .1, .45]); await sleep(1500); await g.look(); const at = await g.on('cut', 0);
    await g.click('鹿に戻る'); await sleep(3000); await g.look(); console.log('     after the fall:', await g.words(), at.map(v => v.toFixed(2)).join(' '));
    return at[1] < .2 || `the cut is still up at ${at[1].toFixed(2)}`;
  },
};
/** Saws off the whole front of the deer, about five kilograms, and hangs it on two forked posts. */
const front = async (g, strong) => {
  for (const [b, x] of [['f0', .34], ['f1', -.34]]) {
    if (strong) await g.sharpen(b);
    await g.stand(b, x, 0, .43);
    if (strong) { await g.drive(b); await g.drive(b); }
  }
  await g.take('s0', .5, [0, (await g.on('f0', 1))[1] + .05, 0]); await sleep(500); await g.look();
  await g.click('肉を取りに行く'); await sleep(2400); await g.click('鹿を切る'); await sleep(2300); await g.click('のこぎり'); await sleep(600);
  await g.drag([[560, 400], [720, 400]], 20); await g.click('切る', 500); await sleep(4200); await g.drag([[632, 425], [830, 510]], 25); await sleep(3000);
  if (await g.button('岩に戻す')) { await g.click('岩に戻す'); await sleep(2500); }
  for (const [x, y] of [[480, 330], [400, 340], [559, 320], [520, 380]]) { if (await g.button('組んだ台に掛ける')) break; await g.drag([[x, y], [x, y]], 1); await sleep(700); }
  await g.click('組んだ台に掛ける'); await sleep(1900); await g.look();
  const ms = `(()=>{const w=window.meatPage.craft.free.world,t=[],go=w.advance.bind(w);w.advance=dt=>{const a=performance.now();go(dt);t.push(performance.now()-a)};window.took=t})()`; await g.ev(ms);
  await g.take('cut', 0, 's0 .5'); await sleep(2000); await g.look(); await sleep(6000); await g.look();
  console.log('     one picture of moving, ms: middle / 95% / most', await g.ev('(()=>{const t=window.took.filter(v=>v>.02).sort((a,b)=>a-b);return [.5,.95,1].map(k=>t[Math.min(t.length-1,Math.floor(k*t.length))].toFixed(2)).join(" / ")})()'));
  const kg = await g.ev('window.meatPage.craft.free.game.body.mass'), at = await g.on('cut', 0), bar = [0, Math.min((await g.on('s0', 0))[1], (await g.on('s0', 1))[1])]; console.log(`     ${strong ? 'driven' : 'pressed'} posts: ${kg.toFixed(1)} kg, cut at ${at.map(v => v.toFixed(2))}, lower end of the bar at ${bar[1].toFixed(2)}`);
  if (kg < 4) return `only ${kg} kg`;
  return bar[1] > .25;
};
games.heavy = async g => {
  const up = await front(g, true); if (up !== true) return up || 'sharp posts that were driven in did not carry it';
  await g.click('この台で焼く'); await sleep(4000); await g.look(); return !!await g.button('早送り') || 'nothing cooks';
};
games.heavyWeak = async g => {
  const up = await front(g, false); if (up !== true) return up || 'posts that stood straight did not carry it';
  await g.ev(`(()=>{const w=window.meatPage.craft.free.world,go=w.advance;window.high=window.held=0;window.fast=0;w.advance=dt=>{go(dt);const hand=w.grasps.length>0;for(const b of w.bodies)if(b.id==='s0'||b.id==='cut')for(const q of b.grains){if(hand)window.held=Math.max(window.held,q.x[1]);else if(window.held){window.high=Math.max(window.high,q.x[1]);window.fast=Math.max(window.fast,Math.hypot(...q.v))}}}})()`);
  const a = await g.on('f0', .9); await g.take('f0', .9, [a[0] + .18, a[1], a[2]]); await sleep(5000); await g.look();
  const low = Math.min((await g.on('s0', 0))[1], (await g.on('s0', 1))[1]), cut = await g.on('cut', 0), [held, high, fast] = await g.ev('[window.held,window.high,window.fast]');
  console.log(`     pushed aside: lower end of the bar at ${low.toFixed(2)}, cut at ${cut.map(v => v.toFixed(2))}, highest ${held.toFixed(2)} in the hand, ${high.toFixed(2)} after, fastest ${fast.toFixed(2)} m/s`);
  return low > .2 ? 'a post that only stood in the earth held when it was pushed' : fast > 1.5 || high > held + .03 || Math.hypot(cut[0], cut[2]) > .6 ? 'it was thrown away when it fell' : true;
};
/** The ordinary page: the button beside the fire opens the free yard, and nothing is lost by looking into it. */
games.choice = async g => {
  const isFree = () => g.ev('!!window.meatPage.craft.free'), isOpen = () => g.ev('window.meatPage.craft.active');
  await g.click('自由に組む', 900); await sleep(1500); await g.look();
  if (!await isFree() || !await g.button('困った時')) return 'the button did not open the free yard';
  await g.click('鹿に戻る'); await sleep(1500); await g.look();
  if (await isFree() || await isOpen()) return 'the free yard did not go away again';
  await g.click('火を起こす', 900); await sleep(1500); await g.look();
  if (await isFree() || !await g.button('お手本を見る')) return 'the yard with lessons is not there any more';
  await g.click('鹿に戻る'); await sleep(1200); await g.click('自由に組む', 900); await sleep(1500);
  const ring = await g.ev("new Set([...window.meatPage.craft.things.values()].filter(t=>t.name==='stone').map(t=>t.to.map(v=>v.toFixed(3)).join())).size"); if (ring !== 6) return `only ${ring} stones about the fire`;
  const up = await games.deer(g); if (up !== true) return up;
  return !await g.button('自由に組む') || 'the button still stands there though the fire burns';
};
/** A phone, fingers only, and somebody who does nothing but what the lesson says. Then the very same fingers without any lesson. */
games.lesson = async g => {
  const tap = async text => { for (let n = 0; n < 100 && !await g.button(text); n++) await sleep(100); await sleep(300); const p = await g.button(text); if (!p) throw Error(`no button ${text}; there are ${await g.words()}`); await g.touch([p], 1, 60); };
  const built = () => g.ev(`(()=>{const f=${free},b=f.world.bodies.find(b=>b.kind==='stick'&&f.look(b).cradled);return b?[b.id,Math.max(0,...f.world.lashes.map(l=>l.wraps)),f.world.bodies.filter(b=>b.plant&&b.plant.depth>.06).length].join():''})()`);
  await sleep(1200); await g.look(); await tap('教わる'); await sleep(500);
  const words = await g.words(), done = [];
  let before = '', same = 0;
  for (let n = 0; n < 50; n++) {
    const l = await g.lesson(); if (!l) return 'the lesson has nothing to say';
    if (l.text !== before) { console.log(`     ${l.no} ${l.move}: ${l.text}`); before = l.text; same = 0; await sleep(1500); await g.look(); } else if (++same > 5) return `the lesson does not go on after: ${l.text}`;
    if (l.move === 'press') break;
    const path = l.path, steps = l.move === 'wind' ? 3 : l.move === 'pound' || l.move === 'whittle' ? 7 : 18;
    done.push([path, steps]); await g.touch(path, steps, 100, undefined, ['carry', 'whittle', 'pound', 'wind'].includes(l.move)); await sleep(500);
  }
  const taught = await built(); if (!before.startsWith('これで台') || !taught) return `it ended at: ${before}`;
  const extra = (await g.words()).split('|').filter(w => !words.includes(w)); if (extra.join() !== '肉を取りに行く') return `the lesson brought other buttons: ${extra}`;
  await tap('教わるのをやめる'); await tap('最初に戻す'); await g.ev(`void(${free}.eye={yaw:.10,pitch:.62,far:2.35})`); await sleep(700);
  for (const [path, steps] of done) { await g.touch(path, steps, 100); await sleep(500); }
  await g.look(); const alone = await built(); console.log(`     taught ${taught}, alone ${alone}`); if (alone.split(',')[0] !== taught.split(',')[0] || alone.split(',')[2] !== '2' || !(+alone.split(',')[1] > 1)) return 'without the lesson the same fingers built something else';
  // Turning with a second finger while the first one holds, a handle, and the pad again.
  const way = () => g.ev(`(()=>{const w=${body('s5')}.rod.way;return [Math.atan2(w[2],w[0]),Math.abs(w[1])]})()`), mid = async () => g.at(await g.on('s5', .5)), m = await mid(); await g.touch([m], 1, 60); await g.look(); if (await g.ev(`${free}.chosen?.id`) !== 's5') return `a touch chose ${await g.ev(`${free}.chosen?.id`)} instead of s5`; const [a] = await way(); await g.touch([m, [m[0] + 30, m[1] + 20]], 8, 50, [60, 0]); await sleep(300); const [b] = await way(); if (Math.abs(b - a) < .6) return `a second finger turned it by ${(b - a).toFixed(2)} only`;
  const m2 = await mid(); await g.touch([m2, [m2[0], m2[1] + 20]], 8, 50, [0, -95]); await sleep(300); const [, up] = await way(); if (up < .9) return `a second finger raised it to ${up.toFixed(2)} only`; await g.look();
  await tap('肉を取りに行く'); await sleep(2500); await g.look();
  return !!await g.button('鹿を切る') || `no way back to the deer: ${await g.words()}`;
};
/** The second half of the lesson: the cut goes on the stand, nearer to the fire, and cooks. */
games.lessonMeat = async g => {
  await g.stand('f0', .34, 0, .43); await g.stand('f1', -.34, 0, .43); await g.take('s0', .5, [0, .46, 0]); await g.click('教わる'); await g.head(); await g.click('組んだ台に掛ける'); await sleep(2500); await g.look();
  let l = await g.lesson(); if (l?.no !== 6) return `instead of the sixth step: ${l?.text}`;
  await g.drag(l.path, 20); await sleep(900); await g.look(); if (!await g.up('cut')) return 'the cut does not hang';
  l = await g.lesson(); if (l?.no !== 7 || l.move !== 'carry') return `instead of the pull: ${l?.text}`;
  const high = (await g.on('cut', 0))[1]; await g.drag(l.path, 20); await sleep(900); const low = (await g.on('cut', 0))[1]; await g.look(); if (low > high - .03) return `the pull went from ${high.toFixed(2)} to ${low.toFixed(2)}`;
  l = await g.lesson(); if (l?.move !== 'press') return `after the pull: ${l?.text}`;
  await g.click('この台で焼く'); await sleep(3500); await g.look(); return !!await g.button('早送り') || 'nothing cooks';
};
/** Fingers that land beside what they mean: about 11 px off (1.8 mm) on a phone. What do they move? Without pictures in between, so it is quick. */
games.slips = async g => {
  const r = await g.ev(`(()=>{
    const c=meatPage.craft,f=c.free,b=document.getElementById('game').getBoundingClientRect(),W=b.width,H=b.height;let seed=7;
    const rnd=()=>{seed=(seed*1103515245+12345)%2147483648;return seed/2147483648},off=()=>Math.sqrt(-2*Math.log(rnd()+1e-9))*Math.cos(6.2832*rnd())*11;
    const held=()=>f.hand?.moved?f.hand.body.id:f.tool?f.tool.kind:'',kind=id=>id[0]==='v'?'vine':id==='knife'?id:id;
    const all=[...f.world.bodies.filter(b=>!b.id.startsWith('m')).map(b=>b.id),'knife','vine'],end=()=>{f.up(true);f.reset()};
    const spot=id=>{const o=f.world.bodies.find(b=>b.id===id),p=o?o.rod.at(.15+.7*rnd()):[...f[id].at].map((v,k)=>k?v:v-(id==='knife'?.15*rnd():0));const q=c.onScreen(p);return [q[0]+off()/W,q[1]+off()/H]};
    const go=(p,px)=>{const a=6.2832*rnd();f.down(p[0],p[1],true);for(let k=1;k<=4;k++)f.move(p[0]+px*k/4*Math.cos(a)/W,p[1]+px*k/4*Math.sin(a)/H)},sel=()=>f.chosen?.id??f.picked?.kind??'';
    const out={n:0,moved:0,slip:0,first:0,found:0,then:0,thenWrong:0,slid:0,hops:0,each:{}},is=id=>{const u=f.pending?.on;return (u?.body?.id??u?.tool?.kind)===id};
    for(const id of all)for(let n=0;n<60;n++){out.n++;
      go(spot(id),60);if(held())out.moved++;end();
      go(spot(id),14);if(held())out.slip++;end();
      const p=spot(id);let t=0;for(;t<4;t++){f.down(p[0],p[1],true);f.up();if(sel()===id)break}
      const e=out.each[id]??=[0,0];if(!t){out.first++;e[0]++}if(t<4){out.found++;go([.15+.7*rnd(),.1+.8*rnd()],60);const q=held();q===id?out.then++:q&&out.thenWrong++}end();
      // Without lifting: the finger slides towards what is meant, up to 35 degrees beside the way, until that shines.
      let q=spot(id),h=0;f.down(q[0],q[1],true);if(!is(id)&&f.pending?.on){f.move(q[0]+16/W,q[1]);f.move(q[0],q[1]);
        for(;h<6&&!is(id);h++){const at=f.hop.at,o=f.world.bodies.find(b=>b.id===id),v=c.onScreen(o?o.rod.at(f.along(at.x,at.y,o.rod).s):f[id].at),a=Math.atan2((v[1]-at.y)*H,(v[0]-at.x)*W)+(rnd()-.5)*1.2;q=[q[0]+25*Math.cos(a)/W,q[1]+25*Math.sin(a)/H];f.move(q[0],q[1])}}
      const ok=is(id);f.up();if(ok&&sel()===id){out.slid++;out.hops+=h;e[1]++}end();}
    f.eye={yaw:.10,pitch:.62,far:2.35};return out})()`), pc = (a, b) => (100 * a / b).toFixed(1) + '%';
  console.log(`     with nothing chosen a drag moves something ${pc(r.moved, r.n)}, a tap that slips 14 px ${pc(r.slip, r.n)}; chosen by the first tap ${pc(r.first, r.n)}, within four ${pc(r.found, r.n)}, by sliding on ${pc(r.slid, r.n)} (${(r.hops / r.slid).toFixed(2)} steps); then dragged anywhere: meant ${pc(r.then, r.found)}, another ${pc(r.thenWrong, r.found)}`);
  console.log('     of 60 each, first tap/sliding:', Object.entries(r.each).map(([k, e]) => k + ' ' + e.join('/')).join('  '));
  await sleep(600); await g.look(); return r.moved / r.n < .03 && r.slip / r.n < .01 && r.found / r.n > .97 && r.slid / r.n > .95 && r.thenWrong / r.found < .02 && r.then / r.found > .95 || 'fingers still move what they do not mean';
};
const view = g => g.ev('meatPage.studio.at.map(v=>+v.toFixed(3))'), open = g => g.ev('meatPage.studio.active');
/** The camera goes round, nearer and aside while the game stands still; the picture is the one that was looked at, and the game's own view is where it was. */
const shoot = async (g, turn, nearer, slide, press) => {
  await press('写真'); await sleep(700); if (!await open(g)) return 'the camera did not open';
  const a = await view(g); await g.look(); await turn(); await sleep(400); const b = await view(g); await g.look();
  await nearer(); await sleep(400); const c = await view(g); await slide(); await sleep(400); const d = await view(g); await g.look();
  console.log('     view at first, turned, nearer, aside:', [a, b, c, d].map(v => v.join(' ')).join(' | '));
  if (Math.abs(b[0] - a[0]) < .3 || Math.abs(c[2] - a[2]) < .1 * a[2] || Math.hypot(...[3, 4, 5].map(k => d[k] - c[k])) < .03) return 'the view did not follow the hand';
  await press('撮る'); for (let n = 0; n < 50 && !await g.ev('meatPage.album.open'); n++) await sleep(100); await sleep(500); await g.look();
  if (!await g.ev("!!document.querySelector('#album>img')?.naturalWidth")) return 'there is no picture';
  await press('もう一枚撮る'); await sleep(500); if (!await open(g) || (await view(g)).join() !== d.join()) return 'the camera did not wait where it was';
  await press('元の向き'); await sleep(400); if ((await view(g)).join() !== a.join()) return 'the first view did not come back';
  await press('やめる'); await sleep(700); await g.look(); return !await open(g) || 'the camera stays open';
};
games.photo = async g => {
  const mouse = (type, x, y, o) => g.call('Input.dispatchMouseEvent', { type, x, y, button: 'none', ...o }), right = async () => { await mouse('mousePressed', 600, 400, { button: 'right', buttons: 2, clickCount: 1 }); for (let n = 1; n < 12; n++) { await mouse('mouseMoved', 600 + 9 * n, 400 - 5 * n, { button: 'right', buttons: 2 }); await sleep(16); } await mouse('mouseReleased', 708, 340, { button: 'right', buttons: 0, clickCount: 1 }); };
  await sleep(1500); const before = await g.ev('[...meatPage.craft.before ? [1] : [], meatPage.pictures]');
  const ok = await shoot(g, () => g.drag([[800, 400], [500, 330]]), async () => { for (let n = 0; n < 5; n++) { await mouse('mouseWheel', 640, 360, { deltaX: 0, deltaY: -80 }); await sleep(40); } }, right, t => g.click(t, 200));
  if (ok !== true) return ok; await sleep(500); return await g.ev('meatPage.pictures') > before.at(-1) && !!await g.button('写真') || 'the game did not go on';
};
games.photoPhone = async g => {
  const tap = async t => { for (let n = 0; n < 50 && !await g.button(t); n++) await sleep(100); const p = await g.button(t); if (!p) throw Error(`no button ${t}; there are ${await g.words()}`); await g.touch([p], 1, 60); };
  const two = async (a, b, c, d) => { const send = (type, ...all) => g.call('Input.dispatchTouchEvent', { type, touchPoints: all.map(([x, y], id) => ({ x, y, id })) }), m = (p, q, t) => p.map((v, k) => v + (q[k] - v) * t); await send('touchStart', a, b); for (let n = 1; n <= 14; n++) { await send('touchMove', m(a, c, n / 14), m(b, d, n / 14)); await sleep(16); } await send('touchEnd'); };
  await sleep(1200); const f = JSON.stringify(await g.ev(`${free}.eye`));
  const ok = await shoot(g, () => g.touch([[400, 200], [560, 170]]), () => two([380, 200], [460, 200], [330, 200], [510, 200]), () => two([380, 200], [460, 200], [420, 160], [500, 160]), tap);
  return ok === true ? JSON.stringify(await g.ev(`${free}.eye`)) === f || 'the view of the yard moved' : ok;
};
/** Choosing and moving are two things: a finger that slides chooses the next thing, and what was chosen goes as the finger goes, wherever that is. */
games.aim = async g => {
  const send = (type, ...all) => g.call('Input.dispatchTouchEvent', { type, touchPoints: all.map(([x, y], id) => ({ x, y, id })) }), sel = () => g.ev(`${free}.chosen?.id??${free}.picked?.kind??''`);
  const places = not => g.ev(`JSON.stringify(${free}.world.bodies.filter(b=>b.id!=='${not}').map(b=>b.grains.map(q=>q.x.map(v=>+v.toFixed(2)))))`), eye = () => g.ev(`(()=>{const e=${free}.eye;return [e.yaw,e.pitch,e.far]})()`);
  const slide = async (from, to, ms = 16) => { await send('touchStart', from); await sleep(50); for (let n = 1; n <= 14; n++) { await send('touchMove', [from[0] + (to[0] - from[0]) * n / 14, from[1] + (to[1] - from[1]) * n / 14]); await sleep(ms); } };
  await sleep(1500); const ids = await g.ev(`${free}.world.bodies.map(b=>b.id)`), was = await places(); let right = 0; const wrong = [];
  // Always from the same long stick, towards what shines not yet.
  for (const id of ids) {
    await g.ev(`void ${free}.drop()`); let p = await g.at(await g.on('s0', .5)), n = 0; await send('touchStart', p); await sleep(40);
    for (let k = 1; k <= 3; k++) await send('touchMove', p = [p[0] + 6, p[1]]);
    for (; n < 12; n++) {
      const way = await g.ev(`(()=>{const f=${free},c=meatPage.craft,at=f.hop?.at,b=${body(id)};if(!at||f.pending.on?.body===b)return;const q=c.onScreen(b.rod.at(f.along(at.x,at.y,b.rod).s)),x=(q[0]-at.x)*16,y=(q[1]-at.y)*9,d=Math.hypot(x,y)||1;return [x/d,y/d]})()`);
      if (!way) break;
      for (let k = 1; k <= 4; k++) { await send('touchMove', [p[0] + way[0] * 6.2 * k, p[1] + way[1] * 6.2 * k]); await sleep(8); } p = [p[0] + way[0] * 24.8, p[1] + way[1] * 24.8];
    }
    await sleep(60); if (id === 'r1') await g.look(); await send('touchEnd'); await sleep(60); const s = await sel(); s === id ? right++ : wrong.push(`${id}>${s}`);
  }
  console.log(`     slid on to ${right} of ${ids.length}; others: ${wrong.join(' ')}`); if (right < ids.length) return 'the finger does not choose what it slides to';
  if (await places() !== was) return 'choosing moved something';
  // The stone, moved with the finger far from it and right over another stick.
  await g.ev(`void ${free}.drop()`); const stone = async () => g.at(await g.on('r0', .5)), m = await stone(); await g.touch([m], 1, 60); if (await sel() !== 'r0') return `a touch chose ${await sel()}`; await g.look();
  for (const [from, to] of [[await g.at(await g.on('s3', .5)), [.88, .034, .33]], [[480, 90], [.58, .034, .60]]]) { // bare earth, and back
    const a = await stone(), c = await g.at(to), dx = c[0] - a[0], dy = c[1] - a[1], rest = await places('r0'); await slide(from, [from[0] + dx, from[1] + dy]); await sleep(300); await g.look(); const b = await stone(); await send('touchEnd'); await sleep(500);
    console.log(`     finger ${Math.hypot(from[0] - a[0], from[1] - a[1]).toFixed(0)} px away went ${dx.toFixed(0)} ${dy.toFixed(0)}, the stone ${(b[0] - a[0]).toFixed(0)} ${(b[1] - a[1]).toFixed(0)}`);
    if (Math.hypot(b[0] - a[0] - dx, b[1] - a[1] - dy) > 12) return 'the stone did not go as the finger went'; if (await places('r0') !== rest) return 'something else moved too'; if (await sel() !== 'r0') return 'it is not chosen any more';
  }
  // Two fingers move the eye while something is chosen, also when one of them came first.
  const all = await places();
  for (const late of [0, 90]) {
    const a = await eye(); let p = [380, 200], q = [460, 200]; if (late) { await send('touchStart', p); for (let n = 0; n < 4; n++) { await send('touchMove', p = [p[0] + 7, p[1]]); await sleep(12); } } await send('touchStart', p, q);
    for (let n = 1; n <= 14; n++) { await send('touchMove', [p[0] + n, p[1] - 2 * n], [q[0] + 6 * n, q[1] - 2 * n]); await sleep(16); } await send('touchEnd'); await sleep(400); const b = await eye();
    if (Math.abs(b[0] - a[0]) < .1 || b[2] > a[2] * .9) return `two fingers moved the eye only from ${a} to ${b}`; if (await places() !== all || await sel() !== 'r0') return 'two fingers moved a thing, or it is not chosen any more';
  }
  const b = await g.button('選ぶのをやめる'); if (!b) return 'no button that ends the choice'; await g.touch([b], 1, 60); if (await sel()) return 'the button did not end the choice';
  await g.ev(`void(${free}.eye={yaw:.10,pitch:.62,far:2.35})`); await sleep(300); await g.touch([await stone()], 1, 60); if (await sel() !== 'r0') return `it cannot be chosen again, but ${await sel()}`; await g.touch([[330, 60]], 1, 60); return !await sel() || 'a touch on nothing did not end the choice';
};
const queue = [...Object.entries(cases), ...Object.entries(games).map(e => [...e, true])].filter(([name]) => !only || name === only);
if (pictures) fs.mkdirSync(pictures, { recursive: true });
await Promise.all([0, 1, 2].map(async () => { while (queue.length) await play(...queue.shift()); }));
console.log(bad ? `${bad} failed` : 'all ok'); process.exit(bad ? 1 : 0);
