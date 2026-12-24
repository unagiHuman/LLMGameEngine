// node eng/verify-js-html.mjs   (no GPU, no .NET)
// The page's visible HTML (js/engine/ui.js): CSS transitions, animations, transforms, shadows and <img> boxes, against values worked out from CSS.
import assert from 'node:assert/strict';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import {fileURLToPath, pathToFileURL} from 'node:url';
const src = path.join(path.dirname(fileURLToPath(import.meta.url)), '..', 'src'), tmp = fs.mkdtempSync(path.join(os.tmpdir(), 'js-html-'));
for (const d of ['Engine.Js/js', 'Engine.Js.Game/js']) for (const f of fs.readdirSync(path.join(src, d))) if (f.endsWith('.js')) fs.copyFileSync(path.join(src, d, f), path.join(tmp, f));
fs.writeFileSync(path.join(tmp, 'package.json'), '{"type":"module"}'); fs.writeFileSync(path.join(tmp, 'a.png'), 'x');
globalThis.__host = {decodeImage: () => ({width: 200, height: 100, data: new Uint8Array(200 * 100 * 4)})};
const {page} = await import(pathToFileURL(path.join(tmp, 'page.js')).href), {installUi} = await import(pathToFileURL(path.join(tmp, 'ui.js')).href);
const measure = (t, px) => t.length * px / 2 + ',' + px * 1.25;
let now = 0, ui, sent;
function open(css, body) {
  page({html: `<style>body{margin:0}${css}</style>${body}`, url: pathToFileURL(path.join(tmp, 'index.html')).href, width: 1000, height: 500});
  sent = []; now = 0;
  for (const k of ['offsetWidth', 'offsetHeight', 'clientWidth', 'clientHeight', 'offsetLeft', 'offsetTop']) delete HTMLElement.prototype[k]; // of the page before
  ui = installUi({document, win: globalThis, measure, image: (...a) => sent.push(a), Element: HTMLElement, Input: HTMLInputElement, Select: HTMLSelectElement});
}
const at = t => JSON.parse(ui.frame(true, now = t)), id = i => document.getElementById(i), style = (i, p) => getComputedStyle(id(i)).getPropertyValue(p);
const near = (a, b, e = .02) => assert.ok(Math.abs(a - b) <= e, `${a} is not ${b}`);

// Lengths, opacity, events and an interrupted transition.
open('div{position:absolute;top:0;width:100px;height:50px;background:#fff}#a{left:0;transition:left 1s linear,opacity 500ms ease-in 100ms}', '<div id="a"></div>');
const seen = []; for (const k of ['transitionrun', 'transitionstart', 'transitionend', 'transitioncancel']) id('a').addEventListener(k, e => seen.push(`${k.slice(10)} ${e.propertyName} ${+e.elapsedTime.toFixed(3)}`));
at(0); id('a').style.left = '200px'; id('a').style.opacity = '0';
near(at(1000)[0][1], 0); near(at(1250)[0][1], 50); near(+style('a', 'opacity'), 1 - .1296, .001); // ease-in is 0.1296 at 0.3
near(at(1500)[0][1], 100); id('a').style.left = '0px'; near(at(1600)[0][1], 120); near(at(1720)[0]?.[1] ?? 120 - 24, 96);
assert.deepEqual(seen.filter(s => s.includes('left')), ['run left 0', 'start left 0', 'cancel left 0.6', 'run left 0', 'start left 0']);
at(2201); near(id('a').getBoundingClientRect().left, 0); assert.equal(seen.at(-1), 'end left 0.6'); // back in the time it had taken
assert.ok(seen.includes('end opacity 0.5'));

// Shown from display: none: no transition by itself; after a read of the layout, from the value read.
open('div{background:#fff;width:10px;height:10px}.t{transition:opacity 1s linear}', '<div id="a" class="t" hidden></div><div id="b" class="t" hidden></div>');
at(0); for (const i of ['a', 'b']) { id(i).hidden = false; id(i).style.opacity = '0'; } void id('b').offsetWidth; for (const i of ['a', 'b']) id(i).style.opacity = '1';
at(10); near(+style('a', 'opacity'), 1); near(+style('b', 'opacity'), 0); at(510); near(+style('b', 'opacity'), .5);

// Colors (premultiplied), shadows, mixed units, auto.
open('#a{width:100px;height:20px;background:rgba(255,0,0,0);box-shadow:none;transition:all 1s linear}', '<div id="a"></div>');
at(0); Object.assign(id('a').style, {background: 'rgba(0,0,255,1)', boxShadow: '0 10px 20px 4px #000', width: '50%', height: 'auto'});
at(100); const half = at(600), f = half.find(i => i[0] === 'f'), s = half.find(i => i[0] === 's');
assert.deepEqual(f[6], [0, 0, 255, .5]); near(f[3], 300); assert.deepEqual(s.slice(6, 12), [0, 5, 10, 2, [0, 0, 0, .5], 0]); assert.equal(f[4] ?? 0, 0);
assert.equal(at(1101).find(i => i[0] === 's')[8], 20);

// Shadow lists: the first is on top; inset after the background; text shadows under the text.
open('#a{width:9px;height:9px;background:#111;border:2px solid #222;box-shadow:1px 1px #f00,inset 0 0 3px blue,2px 2px 0 1px lime;color:#fff;text-shadow:1px 2px 4px #000}', '<div id="a">x</div>');
const kinds = at(0); assert.deepEqual(kinds.map(i => i[0]), ['s', 's', 'f', 's', 'b', 'T', 't']);
assert.deepEqual([kinds[0][10], kinds[1][10], kinds[3].slice(1, 5), kinds[3][11]], [[0, 255, 0, 1], [255, 0, 0, 1], [2, 2, 9, 9], 1]); near(kinds[5][1] - kinds[6][1], 1); near(kinds[5][2] - kinds[6][2], 2);

// Transforms: [a, b, c, d, e, f, scale of the textures] after the clip, boxes, events and clips on both sides of a turn.
open('div{position:absolute;background:#fff}#a{left:100px;top:100px;width:200px;height:100px;transform:translate(-50%,10px) scale(2)}#b{left:10px;top:20px;width:40px;height:20px;transform-origin:left top;transform:rotate(90deg)}#p{left:400px;top:0;width:100px;height:100px;overflow:hidden;transform:none}#t{left:20px;top:20px;width:50px;height:50px;overflow:hidden;transform:rotate(45deg)}#u{left:0;top:0;width:500px;height:10px}',
  '<div id="a"></div><div id="b"></div><div id="p"><div id="t"><div id="u"></div></div></div>');
const placed = at(0), close = (l, m) => { assert.equal(l.length, m.length); l.forEach((v, i) => near(v, m[i])); }, rect = i => { const r = id(i).getBoundingClientRect(); return [r.left, r.top, r.width, r.height]; };
close(placed[0].slice(1, 5), [100, 100, 200, 100]); close(placed[0].at(-1), [2, 0, 0, 2, -300, -140, 2]);
close(rect('a'), [-100, 60, 400, 200]); close(rect('b'), [-10, 20, 20, 40]); assert.equal(id('a').offsetWidth, 200); assert.equal(style('a', 'transform'), 'matrix(2, 0, 0, 2, -100, 10)');
assert.equal(ui.hit(-5, 55).id, 'b'); assert.equal(ui.hit(290, 250).id, 'a'); assert.notEqual(ui.hit(15, 55)?.id, 'b');
const under = placed.at(-1); assert.deepEqual(under[7], [420, 20, 50, 50]); assert.deepEqual(under.at(-1), [[400, 0, 100, 100, 1, 0, 0, 1, 0, 0]]);
assert.equal(ui.hit(445, 45 - 35 + 8)?.id, 'u'); assert.notEqual(ui.hit(505, 45)?.id, 'u');
// A list that matches moves function by function, one that does not by its matrix; a turned box holds its fixed ones.
open('div{position:absolute;background:#fff;width:100px;height:100px;left:0;top:0;transition:transform 1s linear}#c{transform:translateX(0)}#e{transform:rotate(0)}#g{position:fixed;left:5px;top:5px;transition:none}', '<div id="c"></div><div id="d"></div><div id="e"><div id="g"></div></div>');
at(0); id('c').style.transform = 'translateX(50%) rotate(180deg)'; id('d').style.transform = 'scale(3) rotate(90deg)'; id('e').style.transform = 'translateX(100px)';
at(1); const mid = at(501); close(mid[0].at(-1).slice(0, 4), [0, 1, -1, 0]); close(rect('c'), [25, 0, 100, 100]); near(mid[1].at(-1)[0], 2 * Math.SQRT1_2); near(mid[1].at(-1)[6], 2, .01); near(rect('g')[0], 55);
at(1002); at(1003); near(at(1004)[1].at(-1)[6], 3); near(rect('g')[0], 105);

// Animations: frames, var(), easing by frame, direction, fill, delay, pause, restart, events, !important and what is inherited.
const heardA = []; const listen = i => { for (const k of ['start', 'iteration', 'end', 'cancel']) id(i).addEventListener('animation' + k, e => heardA.push(`${i} ${k} ${e.animationName} ${+e.elapsedTime.toFixed(3)}`)); };
open('@keyframes go{from{left:0;color:#000}50%{left:var(--far);animation-timing-function:steps(2,end)}to{left:200px;color:#fff}}@keyframes fade{from{opacity:0}}@keyframes keep{to{width:50px}}div{position:absolute;background:#fff;width:10px;height:10px;top:0}#a{--far:100px;animation:go 1s linear 2 alternate}#b{animation:fade .4s linear .1s both}#c{width:20px!important;animation:keep 1s forwards}#d{animation:keep 200ms linear forwards}',
  '<div id="a">x</div><div id="b"></div><div id="c"></div><div id="d"></div>');
listen('a'); listen('b'); const left = t => (at(t), rect('a')[0]);
near(left(1000), 0); near(+style('b', 'opacity'), 0); near(left(1250), 50); near(rect('d')[2], 50); near(left(1300), 60); near(+style('b', 'opacity'), .5);
const white = at(1500).find(i => i[0] === 't')[8]; for (const v of white.slice(0, 3)) near(v, 127.5, .6); near(left(1600), 100); near(left(1800), 150); near(left(2250), 100 + 50); near(rect('c')[2], 20); near(left(2750), 50);
near(left(3001), 0); assert.equal(style('a', 'left'), ''); assert.deepEqual(heardA, ['a start go 0', 'b start fade 0', 'b end fade 0.4', 'a iteration go 1', 'a end go 2']);
heardA.length = 0; id('a').style.animation = 'none'; void id('a').offsetWidth; id('a').style.animation = ''; near(left(3100), 0); near(left(3200), 20); // the usual way to start again
id('a').style.animationPlayState = 'paused'; left(3300); near(left(3900), 40); id('a').style.animationPlayState = ''; near(left(4000), 40); near(left(4050), 50);
id('a').hidden = true; id('a').style.display = 'none'; at(4100); at(4120); assert.deepEqual(heardA, ['a start go 0', 'a cancel go 0.25'].map((v, i) => i ? heardA[1] : v)); assert.match(heardA[1], /^a cancel go/);
id('a').style.display = ''; id('a').hidden = false; near(left(5000), 0); near(left(5100), 20);

// Heights in % of a box whose height is given, stretched or the window's, and not of one that follows its content.
open('html,body{height:100%}.h{height:50%;background:#fff;width:10px}#b{position:absolute;box-sizing:border-box;border:2px solid #000;padding:3px;width:100px;height:50px}#d{display:flex;height:80px;width:90px}#d>div{align-self:stretch}#m{display:flex;align-items:center;height:30px}',
  '<div class="h" id="a"></div><div id="b"><div class="h" id="c"></div></div><div id="d"><div><div class="h" id="e"></div></div></div><div><div class="h" id="f">x</div></div><div id="m"><i class="h" id="g" style="display:block"></i></div>');
at(0); assert.deepEqual(['a', 'c', 'e', 'f', 'g'].map(i => rect(i)[3]), [250, 20, 40, 20, 15]);
// The shadow of a flex box is not drawn again around its text.
open('#a{display:flex;box-shadow:0 0 4px #000}', '<div id="a">x</div>'); assert.equal(at(0).filter(i => i[0] === 's').length, 1);

// Images: 200 x 100 pixels.
open('img{display:block}', '<img id="a" src="a.png"><img id="b" src="a.png" width="50"><img id="c" src="a.png" style="width:100px;height:100px;object-fit:cover"><img id="d" src="a.png" style="max-height:20px"><div style="display:flex;height:40px"><img id="e" src="a.png"></div>');
at(0); await new Promise(r => { let n = 5; for (const i of 'abcde') id(i).addEventListener('load', () => --n || r()); });
const box = i => { const r = id(i).getBoundingClientRect(); return [r.width, r.height]; }, drawn = at(20);
assert.deepEqual(['a', 'b', 'c', 'd', 'e'].map(box), [[200, 100], [50, 25], [100, 100], [40, 20], [80, 40]]);
assert.deepEqual(drawn[2][6], [50, 0, 100, 100]); assert.equal(sent.length, 5); at(40); assert.equal(sent.length, 5);
id('a').remove(); at(60); assert.deepEqual(sent.at(-1), [1, 0, 0, null]);
fs.rmSync(tmp, {recursive: true, force: true}); console.log('js html: all checks passed');
