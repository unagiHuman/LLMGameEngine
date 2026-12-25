// node eng/verify-js-reuse.mjs   (Node 24; no GPU, no .NET)
// What is left out because nothing changed must be what working everything out gives:
//  js/engine/matrices.js (skipStillObjects) against three.js, and the page's HTML (js/engine/ui.js) against a second one that keeps nothing.
import {registerHooks} from 'node:module';
import assert from 'node:assert/strict';
import fs from 'node:fs';
const three = new URL('../third_party/three/r174/build/three.module.js', import.meta.url).href;
registerHooks({resolve: (s, c, next) => s === 'three' ? {url: three, shortCircuit: true} : next(s.startsWith('./') && c.parentURL?.includes('/Engine.Js.Game/') && !fs.existsSync(new URL(s, c.parentURL)) ? new URL('../src/Engine.Js/js/' + s.slice(2), import.meta.url).href : s, c)}); // the two folders are one in a game
const THREE = await import('three'), {skipStillObjects} = await import('../src/Engine.Js.Game/js/matrices.js');
let seed = 7; const rnd = () => (seed = (seed * 16807) % 2147483647) / 2147483647, pick = a => a[Math.floor(rnd() * a.length)];

// ---- matrices: two equal trees, one updated by three.js's own function
const proto = THREE.Object3D.prototype, original = proto.updateMatrixWorld;
const make = () => { const all = [new THREE.Scene()]; for (let i = 0; i < 400; i++) { const o = i % 40 === 7 ? new THREE.PerspectiveCamera() : i % 40 === 9 ? new THREE.Bone() : new THREE.Object3D(); all[Math.floor(i / 3)].add(o); all.push(o); } return all; };
const A = make(), B = make(), same = (a, b, what) => { for (let i = 0; i < 16; i++) assert.ok(Object.is(a.elements[i] + 0, b.elements[i] + 0), `${what}[${i}] ${a.elements[i]} ${b.elements[i]}`); };
let made = 0; const count = o => { const f = o.multiplyMatrices; o.multiplyMatrices = function (...a) { made++; return f.apply(this, a); }; }; B.forEach(o => count(o.matrixWorld));
let checked = 0, frames = 1500;
const run = (root, f) => { proto.updateMatrixWorld = f; root.updateMatrixWorld(); proto.updateMatrixWorld = original; };
skipStillObjects(THREE.Object3D); const still = proto.updateMatrixWorld;
const both = f => { f(A); f(B); };
for (let k = 0; k < frames; k++) {
  for (let n = Math.floor(rnd() * 5); n > 0; n--) {
    const i = 1 + Math.floor(rnd() * 400), j = Math.floor(rnd() * 400), v = rnd() * 9 - 4, what = Math.floor(rnd() * 13);
    both(T => { const o = T[i]; switch (what) {
      case 0: o.position.x = v; break; case 1: o.rotation.y = v; break; case 2: o.scale.setScalar(v); break; case 3: o.quaternion.set(v, 1, 0, 2).normalize(); break;
      case 4: o.matrixAutoUpdate = !o.matrixAutoUpdate; break;
      case 5: if (!o.matrixAutoUpdate) o.matrix.makeTranslation(v, 1, 2); break;                       // without matrixWorldNeedsUpdate, as many pages do
      case 6: { let up = T[j]; for (let p = up; p; p = p.parent) if (p === o) up = null; if (up) up.add(o); break; }   // another parent
      case 7: o.matrixWorldAutoUpdate = !o.matrixWorldAutoUpdate; break;
      case 8: if (!o.matrixWorldAutoUpdate) o.matrixWorld.makeTranslation(1, v, 3); break;
      case 9: o.updateWorldMatrix(true, v > 0); break; case 10: o.updateMatrix(); break;
      case 11: o.applyMatrix4(new THREE.Matrix4().makeRotationX(v)); break;
      case 12: { const p = o.position.x; o.position.x = v; o.updateWorldMatrix(false, false); o.position.x = p; break; }  // there and back
    } });
  }
  run(A[0], original); run(B[0], still);
  if (rnd() < .1) { const i = Math.floor(rnd() * 400); proto.updateMatrixWorld = original; A[i].updateMatrixWorld(true); proto.updateMatrixWorld = still; B[i].updateMatrixWorld(true); proto.updateMatrixWorld = original; }
  for (let i = 0; i <= 400; i++) { same(A[i].matrix, B[i].matrix, `frame ${k} object ${i} matrix`); same(A[i].matrixWorld, B[i].matrixWorld, `frame ${k} object ${i} matrixWorld`); checked += 2; }
}
{ const T = make(); T.forEach(o => count(o.matrixWorld)); run(T[0], still); made = 0; run(T[0], still); assert.equal(made, 0, 'a still tree is worked out again'); T[1].position.x = 1; run(T[0], still); let under = 0; T[1].traverse(() => { under++; }); assert.equal(made, under, 'only what moved'); }
// check: a matrix written by hand is named and put right
{ proto.updateMatrixWorld = still; skipStillObjects(THREE.Object3D, {check: true}); const s = new THREE.Scene(), o = new THREE.Mesh(), said = [], e = console.error; o.name = 'door'; s.add(o); s.updateMatrixWorld(); o.matrix.makeTranslation(1, 2, 3); console.error = m => said.push(m); s.updateMatrixWorld(); s.updateMatrixWorld(); console.error = e; assert.equal(said.length, 1); assert.match(said[0], /JS_STILL_MATRIX_WRITTEN.*door/); assert.equal(o.matrix.elements[12], 0); }
console.log(`matrices: ${checked} equal to three.js's`);

// ---- HTML: two UIs over one document
const {page} = await import('../src/Engine.Js/js/page.js'), {installUi} = await import('../src/Engine.Js.Game/js/ui.js');
const html = `<!doctype html><html><head><style>body{margin:0;color:#fff;font-size:16px} .p{position:absolute;padding:4px;background:rgba(0,0,0,.5)} .p b{color:red} #a.on{color:lime;font-size:20px} #a:hover{background:#333} button:active{color:blue} p:empty{height:30px;background:#111} .row{display:flex;gap:4px} .row>*:nth-child(2){flex-grow:1} @media (max-width:500px){.p{padding:9px}} input:checked{width:30px} button:focus{border-color:red}</style></head>
<body><canvas id="c"></canvas><div class="p" id="a" style="left:10px;top:10px">Hello <b>world</b> and more</div><div class="p" id="b"><p id="e"></p><button id="k">push</button><input type="checkbox" id="x"><input type="range" id="g" min="0" max="10"><select id="s"><option>one</option><option>two</option></select></div><div class="row" id="r"><span>1</span><span>2</span><span>3</span></div></body></html>`;
const pg = page({html, url: 'http://localhost/', width: 800, height: 600, makeGl: () => ({})}), document = pg.document ?? globalThis.document, win = globalThis, H = {Element: win.HTMLElement, Input: win.HTMLInputElement, Select: win.HTMLSelectElement};
let sizes = 0; const measure = (t, px, w) => { sizes++; return `${t.length * px * .5 * (w >= 600 ? 1.1 : 1)},${px * 1.2}`; };
const kept = installUi({document, win, measure, ...H}), full = installUi({document, win, measure, ...H, reuse: false}), $ = id => document.getElementById(id);
let nulls = 0, lists = 0; const N = 6000;
for (let k = 0; k < N; k++) {
  if (rnd() < .6) for (let n = 1 + Math.floor(rnd() * 2); n > 0; n--) { const el = pick(['a', 'b', 'e', 'k', 'r'].map($)), v = Math.floor(rnd() * 40); switch (Math.floor(rnd() * 19)) {
    case 0: el.style.left = v + 'px'; break; case 1: el.style.opacity = String(v / 40); break; case 2: $('a').textContent = 'text ' + v; break; case 3: $('a').classList.toggle('on'); break;
    case 4: el.hidden = !el.hidden; break; case 5: $('e').textContent = v < 20 ? '' : 'x' + v; break; case 6: el.style.color = v < 20 ? '' : 'rgb(' + v + ',0,0)'; break; case 7: { const s = document.createElement('span'); s.textContent = 'n' + v; $('r').appendChild(s); break; }
    case 8: { const c = $('r').childNodes; if (c.length > 1) $('r').removeChild(c[v % c.length]); break; } case 9: $('x').checked = !$('x').checked; break; case 10: $('g').value = String(v / 4); break; case 11: $('s').selectedIndex = v % 2; break;
    case 12: pg.resize(v < 20 ? 400 : 800, 600, 1); break; case 13: el.style.fontSize = 10 + v + 'px'; break; case 14: el.style.setProperty('--w', v); break; case 15: (v < 20 ? $('k') : document.body).focus(); break;
    case 16: { const s = document.getElementsByTagName('style')[0]; s.textContent = s.textContent.replace(/\.p b\{color:\w+\}/, `.p b{color:${v < 20 ? 'red' : 'blue'}}`); break; }
    case 17: { const t = pick(['a', 'k', 'r', 'c'].map($)), type = pick(['pointermove', 'pointercancel', 'pointerleave']); for (const u of [kept, full]) u.after(type, t, {}, {clientX: 1, clientY: 1}); break; }
    case 18: { const r = $('r'); if (r.childNodes.length > 1) r.insertBefore(r.childNodes[r.childNodes.length - 1], r.childNodes[0]); break; } } }
  const force = rnd() < .01, a = kept.frame(force), b = full.frame(force); assert.equal(a, b, 'step ' + k); a === null ? nulls++ : lists++;
  const e = pick(['a', 'k', 'r'].map($)), x = rnd() * 800, y = rnd() * 100; assert.equal(kept.hit(x, y), full.hit(x, y));
}
assert.ok(nulls > 1000 && lists > 1000);
console.log(`HTML: ${lists} display lists equal, ${nulls} frames without a change`);
const time = u => { const t = performance.now(); for (let i = 0; i < 2000; i++) { $('a').style.left = i % 100 + 'px'; u.frame(); } return (performance.now() - t) / 2000; }, still1 = u => { const t = performance.now(); for (let i = 0; i < 2000; i++) u.frame(); return (performance.now() - t) / 2000; };
time(full); time(kept); console.log(`one place moves: all ${time(full).toFixed(3)} ms, kept ${time(kept).toFixed(3)} ms; nothing moves: all ${still1(full).toFixed(3)} ms, kept ${still1(kept).toFixed(3)} ms`);
// ---- what moves by itself: the same pages and the same steps twice, with and without reuse. Each page has its own seed.
globalThis.__host = {decodeImage: b => ({width: 20 + b.length % 7, height: 10, data: new Uint8Array(4 * 10 * (20 + b.length % 7))})};
const png = k => 'data:image/png;base64,' + Buffer.from('x'.repeat(k + 1)).toString('base64');
const moving = `<!doctype html><html><head><style>body{margin:0;color:#fff;font-size:16px} .p{position:absolute;padding:4px;background:rgba(0,0,0,.5)} .t{transition:opacity 200ms linear,left .1s ease-in 50ms} .w{animation:w .3s ease-out 2} .s{animation:w 1s infinite alternate} .f{animation:w .1s forwards}
@keyframes w{from{transform:translate(0,0)}to{transform:translate(20px,5px) scale(1.5)}} .q::before{content:attr(data-n) "!";color:red} .q.on::after{content:"after"} .g{background-image:url("${png(3)}")} .r{transform:rotate(10deg)} .h{display:none} input:placeholder-shown{opacity:.5} .c{clip-path:circle(40%)}</style></head>
<body><canvas id="c"></canvas><div class="p t" id="a" style="left:10px">Hello <b>world</b></div><div class="p q" id="b" data-n="1">text<i id="i">inner</i></div><img id="m" src="${png(1)}"><div class="p" id="d"><input id="n" placeholder="name"><button id="k">push</button></div><svg id="v" width="40" height="40"><circle id="o" cx="20" cy="20" r="10" fill="red"/></svg><dialog id="l"><p>asked</p><button id="y">yes</button></dialog><details id="z"><summary>more</summary><p>hidden text</p></details><progress id="u" max="10" value="3"></progress><canvas id="j" width="30" height="20"></canvas><div class="p" style="width:3rem;height:1rem">rem</div></body></html>`;
const play = (seed0, reuse) => {
  seed = seed0; for (const k of ['offsetWidth', 'offsetHeight', 'clientWidth', 'clientHeight', 'offsetLeft', 'offsetTop']) delete win.HTMLElement.prototype[k];
  const pg = page({html: moving, url: 'http://localhost/', width: 800, height: 600, makeGl: () => ({})}), document = pg.document ?? globalThis.document, $ = id => document.getElementById(id), out = [], sent = new Map(), log = [];
  const ui = installUi({document, win, measure, image: (id, w, h, px) => { if (px) sent.set(id, w + 'x' + h + '#' + px.reduce((n, v) => (n * 31 + v) | 0, 7)); else sent.delete(id); }, Element: win.HTMLElement, Input: win.HTMLInputElement, Select: win.HTMLSelectElement, reuse}); pg.setUi?.(ui);
  for (const t of ['transitionrun', 'transitionend', 'transitioncancel', 'animationstart', 'animationiteration', 'animationend', 'animationcancel']) document.addEventListener(t, e => log.push(t + (e.propertyName ?? e.animationName)));
  let now = 0, nulls = 0, last = null; const step = async k => {
    if (rnd() < .25) for (let n = 1 + Math.floor(rnd() * 2); n > 0; n--) { const el = $(pick(['a', 'b', 'i', 'd', 'm', 'k', 'v'])), v = Math.floor(rnd() * 40); switch (Math.floor(rnd() * 30)) {
      case 0: el.style.opacity = String(v / 40); break; case 1: el.style.left = v + 'px'; break; case 2: el.classList.toggle(pick(['t', 'w', 's', 'f'])); break; case 3: el.classList.toggle('h'); break; case 4: $('b').setAttribute('data-n', v); break;
      case 5: $('b').classList.toggle('on'); break; case 6: $('i').textContent = 'n' + v; break; case 7: $('m').src = png(v % 9); break; case 8: el.classList.toggle('g'); break; case 9: el.style.transform = v < 20 ? '' : `scale(${1 + v / 40})`; break;
      case 10: $('o').setAttribute('r', String(v / 3)); break; case 11: log.push(el.offsetWidth); break; case 12: { const was = el.style.opacity; el.style.opacity = '0'; log.push(getComputedStyle(el).opacity); el.style.opacity = was; break; }
      case 13: $(pick(['n', 'k'])).focus(); break; case 14: document.activeElement?.blur?.(); break; case 15: $('n').value = v < 20 ? '' : 'v' + v; break; case 16: el.animate([{opacity: 0}, {opacity: 1}], {duration: 100 + v}); break; case 17: el.classList.toggle('c'); break;
      case 18: el.style.animationPlayState = v < 20 ? 'paused' : 'running'; break; case 19: { const m = document.createElement('img'); m.src = png(v % 5); m.id = 'new'; $('d').appendChild(m); break; } case 20: $('new')?.remove(); break; case 21: pg.resize(v < 20 ? 700 : 800, 600, 1); break;
      case 22: $('l').open ? $('l').close() : v < 25 ? $('l').showModal() : $('l').show(); break; case 23: $('z').open = !$('z').open; break; case 24: $('u').value = v / 4; break; case 25: { const c = $('j').getContext('2d'); c.fillStyle = 'rgb(' + v + ',0,0)'; c.fillRect(0, 0, v, 9); break; }
      case 26: document.documentElement.style.fontSize = 10 + v % 8 + 'px'; break; case 27: el.toggleAttribute('inert'); break; case 28: el.style.left = v + 'px'; log.push(JSON.stringify(el.getBoundingClientRect())); break; case 29: { const w = win.innerWidth / 2; log.push(String(document.elementFromPoint(w, v)?.id)); break; } } }
    now += rnd() < .02 ? 3000 : 16; if (k % 3 === 0) await new Promise(r => setImmediate(r)); // files arrive
    const a = ui.frame(rnd() < .01, now); if (a === null) nulls++; else last = a; const e = ui.hit(rnd() * 800, rnd() * 60);
    // The numbers of the pictures depend on when they are made: their sizes and pixels are compared.
    out.push(JSON.stringify(JSON.parse(last).map(q => q[0] === 'i' ? [...q.slice(0, 5), sent.get(q[5]) ?? null, ...q.slice(6)] : q)) + (e?.id ?? '-') + log.splice(0).join());
  };
  return (async () => { for (let k = 0; k < 700; k++) await step(k); return {out, nulls, held: sent.size}; })();
};
let whole = 0; for (let k = 1; k <= 12; k++) { const a = await play(k * 1000 + 1, false), b = await play(k * 1000 + 1, true); a.out.forEach((v, i) => assert.equal(b.out[i], v, `page ${k} step ${i}`)); assert.ok(b.held <= a.held + 2, 'pictures are kept too long'); whole += a.out.length; }
console.log(`HTML that moves: ${whole} frames equal`);
console.log('JS_REUSE PASS'); process.exit(0);
