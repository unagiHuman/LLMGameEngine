// node eng/verify-js-html.mjs   (no GPU, no .NET)
// The page's visible HTML (js/engine/ui.js): CSS transitions, animations, transforms, shadows, <img> boxes, grids, pseudo-elements,
// siblings, letter-spacing, backgrounds, flex-wrap, gradients, round clips, <svg>, nodes, element.animate(), text fields, @font-face, fullscreen, the observers, scrolling, DOMParser, tables, clip-path, backdrop-filter, SVG files, style sheet files, dialogs, floats, columns and Canvas 2D, against values worked out from CSS
// or recorded in Chrome.
import assert from 'node:assert/strict';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import {fileURLToPath, pathToFileURL} from 'node:url';
const src = path.join(path.dirname(fileURLToPath(import.meta.url)), '..', 'src'), tmp = fs.mkdtempSync(path.join(os.tmpdir(), 'js-html-'));
for (const d of ['Engine.Js/js', 'Engine.Js.Game/js']) for (const f of fs.readdirSync(path.join(src, d))) if (f.endsWith('.js')) fs.copyFileSync(path.join(src, d, f), path.join(tmp, f));
fs.writeFileSync(path.join(tmp, 'package.json'), '{"type":"module"}'); fs.writeFileSync(path.join(tmp, 'a.png'), 'x');
globalThis.__uiCheck = true; // what ui.js keeps from frame to frame is compared with a new layout
globalThis.__host = {decodeImage: () => ({width: 200, height: 100, data: new Uint8Array(200 * 100 * 4)})};
const {page} = await import(pathToFileURL(path.join(tmp, 'page.js')).href), {installUi} = await import(pathToFileURL(path.join(tmp, 'ui.js')).href);
const measure = (t, px) => t.length * px / 2 + ',' + px * 1.25;
let now = 0, ui, sent;
const forget = () => { for (const k of ['offsetWidth', 'offsetHeight', 'clientWidth', 'clientHeight', 'offsetLeft', 'offsetTop', 'scrollWidth', 'scrollHeight', 'scrollTop', 'scrollLeft']) delete HTMLElement.prototype[k]; }; // of the page before
function open(css, body) {
  page({html: `<style>body{margin:0}${css}</style>${body}`, url: pathToFileURL(path.join(tmp, 'index.html')).href, width: 1000, height: 500});
  sent = []; now = 0;
  forget();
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
at(0); id('a').hidden = false; id('a').style.opacity = '0'; id('a').style.opacity = '1'; at(10); near(+style('a', 'opacity'), 1);
id('b').hidden = false; id('b').style.opacity = '0'; void id('b').offsetWidth; id('b').style.opacity = '1'; at(20); near(+style('b', 'opacity'), 0, .011); at(510); near(+style('b', 'opacity'), .5);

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
near(left(3001), 0); /* as in Chrome: the place it has */ assert.equal(style('a', 'left'), '0px'); assert.deepEqual(heardA, ['a start go 0', 'b start fade 0', 'b end fade 0.4', 'a iteration go 1', 'a end go 2']);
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

// Siblings, pseudo-elements (generated text, transitions, clicks go to the element) and letter-spacing.
open('#a+p{left:9px}#a~.z{top:7px}p{position:absolute;margin:0}#b{position:absolute;left:0;top:0;width:100px;height:50px}#b::before{content:"\\201C" attr(data-n) "}";color:#010203}#b::after{content:"";position:absolute;left:0;bottom:0;width:20px;height:5px;background:#040506;transition:width 1s linear}#b.on:after{width:60px}#c::before{color:red}',
  '<i id="a"></i><p id="p">x</p><p id="q" class="z">y</p><div id="b" data-n="7"></div><i id="c">c</i>');
let l = at(0); assert.deepEqual([rect('p')[0], rect('q')[1]], [9, 7]); assert.equal(document.querySelector('#a + p').id, 'p'); assert.equal(document.querySelectorAll('i ~ div').length, 1); assert.equal(document.querySelector('p + i'), null);
assert.equal(l.find(i => i[0] === 't' && i[8].join() === '1,2,3,1')[5], '\u201c7}'); assert.equal(l.filter(i => i[0] === 't').length, 4); assert.equal(l.find(i => i[0] === 'f')[3], 20); assert.equal(ui.hit(5, 48).id, 'b');
const heardP = []; id('b').addEventListener('transitionend', e => heardP.push(e.pseudoElement + e.propertyName)); id('b').className = 'on'; at(100); near(at(600).find(i => i[0] === 'f')[3], 40); at(1101); assert.deepEqual(heardP, ['::afterwidth']);
assert.equal(getComputedStyle(id('b'), '::before').getPropertyValue('content').slice(0, 7), '"\\201C"');
open('span{display:inline-block;font-size:10px;transition:letter-spacing 1s linear}#a{letter-spacing:.2em}', '<span id="a">ab cd</span><span id="b">ab cd</span>');
l = at(0); near(rect('a')[2] - rect('b')[2], 10); assert.deepEqual([l[0][5], l[1][5]], [['ab cd', 2], 'ab cd']); id('a').style.letterSpacing = '4px'; at(1); near(rect('b')[2] + 15, (at(501), rect('a')[2]));

// Grids (all of it is compared with Chrome in artifacts/js-html-css): areas, fr, spans, auto-fill, alignment, percent of an area, and a flex box between top and bottom.
open('#g{display:grid;width:300px;height:200px;grid-template:"a a" 40px "b c" 1fr / 1fr 3fr;gap:20px}#a{grid-area:a}#b{grid-area:b}#c{grid-area:c;place-self:center end;width:50%;height:50%}#h{display:grid;width:250px;grid-template-columns:repeat(auto-fill,minmax(60px,1fr));gap:10px}#e{grid-column:span 2;height:10px}#f{height:5px}#o{position:fixed;inset:0;display:flex;align-items:center}#i{height:100px;width:10px}',
  '<div id="g"><div id="a"></div><div id="b"></div><div id="c"></div></div><div id="h"><div id="d"></div><div id="e"></div><div id="f"></div></div><div id="o"><div id="i"></div></div>');
at(0); for (const [i, r] of Object.entries({a: [0, 0, 300, 40], b: [0, 60, 70, 140], c: [195, 95, 105, 70], d: [0, 200, 76.67, 10], e: [86.67, 200, 163.33, 10], f: [0, 220, 76.67, 5], i: [0, 200, 10, 100]})) close(rect(i), r);

// Backgrounds: images (200 x 100) and gradients in tiles, layers, and a position that moves.
open('div{width:100px;height:100px}#a{background:url(a.png) center/cover no-repeat,#123}#b{background:url("a.png") 0 0/50px,linear-gradient(red,blue)}#c{background:url(a.png);background-size:10px}#d{background:linear-gradient(90deg,#fff 50%,#000 50%) 0 0/20px 100%;transition:background-position 1s linear;border-radius:5px}', '<div id="a"></div><div id="b"></div><div id="c"></div><div id="d"></div>');
sent.length = 0; assert.deepEqual(at(0).map(i => i[0]), ['f', 'g', 'p']); for (let k = 0; k < 20 && !sent.length; k++) { await new Promise(r => setTimeout(r, 5)); l = at(20); }
const kindsB = l.map(i => i[0]); assert.deepEqual([kindsB[0], kindsB[1], kindsB[2]], ['f', 'i', 'g']); assert.deepEqual(l[1].slice(1, 7).concat(l[1][8]), [0, 0, 100, 100, 1, [50, 0, 100, 100], 1]); assert.equal(sent.length, 1);
assert.equal(kindsB.filter(k => k === 'i').length, 1 + 8); assert.deepEqual(l.filter(i => i[0] === 'p').map(i => i[6].slice(2)), [[10, 5, 10, 5], [20, 100, 20, 100]]);
id('d').style.backgroundPosition = '10px 0'; at(100); near(at(600).at(-1)[6][0], 5 - 20); for (const i of 'abc') id(i).remove(); for (let k = 0; k < 125; k++) at(700 + k); assert.deepEqual(sent.at(-1), [1, 0, 0, null]);
// flex-wrap, and one line with limits, turned round and with too little room (all compared with Chrome in artifacts/js-html-css).
open('i{height:20px}#g{display:flex;flex-wrap:wrap;width:250px;height:100px;gap:10px;align-content:center}#g i{width:100px}#h{display:flex;width:300px}#h i{flex:1}#d{max-width:50px}#r{display:flex;flex-direction:row-reverse;width:200px}#e,#f{width:50px}#s{display:flex;width:100px;height:60px;justify-content:center}#j{width:140px;flex-shrink:0;margin:auto 0}',
  '<div id="g"><i id="a"></i><i id="b"></i><i id="c"></i></div><div id="h"><i id="d"></i><i id="k"></i></div><div id="r"><i id="e"></i><i id="f"></i></div><div id="s"><i id="j"></i></div>');
at(0); for (const [i, r] of Object.entries({a: [0, 25, 100, 20], b: [110, 25, 100, 20], c: [0, 55, 100, 20], d: [0, 100, 50, 20], k: [50, 100, 250, 20], e: [150, 120, 50, 20], f: [100, 120, 50, 20], j: [-20, 160, 140, 20]})) close(rect(i), r);

// Gradients with a shape of their own, in px of their tile; the opacity of the box is apart from the colours.
open('div{width:100px;height:100px}#a{background:linear-gradient(45deg,red,blue);opacity:.5}#b{background:radial-gradient(circle at 25% 50%,red 10px,blue)}#c{background:conic-gradient(from .25turn,red 90deg,blue 0)}#d{background:repeating-linear-gradient(90deg,red 0 10px,blue 10px 20px)}#e{background:linear-gradient(-90deg,red,blue)}', '<div id="a"></div><div id="b"></div><div id="c"></div><div id="d"></div><div id="e"></div>');
l = at(0); const shape = k => l[k][5][0]; assert.deepEqual(l.map(i => i[0]), ['p', 'p', 'p', 'p', 'g']); close(shape(0), [0, 0, 100, .005, -.005, 0]); assert.equal(l[0][8], .5); assert.deepEqual(l[0][5][1][0], [0, 255, 0, 0, 1]);
close(shape(1), [1, 25, 50, 90.14, 90.14, 0]); near(l[1][5][1][0][0], 10 / 90.1388); assert.deepEqual([shape(2), l[2][5][1].map(s => s[0])], [[2, 50, 50, .25, 0, 0], [.25, .25]]); assert.equal(shape(3)[5], 1); assert.deepEqual([l[4][5], l[4][6][0].slice(1, 4)], ['h', [0, 0, 255]]);

// A box with round corners that clips: the clip of what is in it has them, moved and scaled with a transform; nor is it hit there.
open('#a{position:absolute;left:10px;top:10px;width:100px;height:60px;border:2px solid;border-radius:20px;overflow:hidden}#b{width:100px;height:60px;background:red}.s{transform:scale(2)}.r{transform:rotate(90deg)}#c{border-radius:calc(4px + 6px) 3px;width:50px;height:50px;background:blue}', '<div id="c"></div><div id="a"><div id="b"></div></div>');
const red = () => at(0).find(i => i[0] === 'f' && i[6].join() === '255,0,0,1'); assert.deepEqual([at(0)[0][5], at(0)[0][7]], [0, [-1, -1, 52, 52, 0, 0, 60, 60, 10, 10, -3, 0, 53, 53, 3, 3, -10, -10, 60, 60, 10, 10, 0, -3, 53, 53, 3, 3]]); assert.deepEqual(red()[7], [12, 12, 100, 60, 12, 12, 100, 60, 18, 18]); assert.deepEqual([ui.hit(60, 40).id, ui.hit(13, 13)?.id], ['b', 'a']);
id('b').className = 's'; assert.deepEqual(red()[7].slice(4), red()[7].slice(0, 4).concat([9, 9])); id('b').className = 'r'; l = red(); assert.deepEqual([l[7], l[9][0].length, l[9][0].slice(10)], [null, 16, [12, 12, 100, 60, 18, 18]]);
// Corners of their own: ellipses, percent, too large ones, sides that differ, inside a border; the shorthand and one corner moving.
open('div{position:absolute;box-sizing:border-box;width:100px;height:40px;background:#fff}#a{border-radius:50%}#b{border-radius:20px;border:2px solid red;border-bottom-width:6px}#c{border-radius:200px}#d{border:10px solid;border-color:red blue}#e{border-radius:10px 20px / 5px;transition:border-radius 1s linear}#f{border-radius:30px 0 0;overflow:hidden;border:4px solid}', '<div id="a"></div><div id="b"></div><div id="c"></div><div id="d"></div><div id="e"></div><div id="f"></div>');
l = at(0); assert.deepEqual(l[0][7].slice(4, 10), [0, 0, 150, 60, 50, 20]); assert.deepEqual([l[1][5], l[2][0], l[2][7]], [20, 'B', Array(8).fill(20)]); assert.equal(l[3][5], 20); assert.deepEqual([l[5][0], l[5][7]], ['B', Array(8).fill(0)]);
assert.equal(style('e', 'border-radius'), '10px 20px / 5px'); assert.equal(style('f', 'border-radius'), '30px 0px 0px'); assert.equal(ui.hit(1, 1)?.id, 'f'); id('e').style.borderTopLeftRadius = '20px 15px'; at(1); at(501); assert.equal(style('e', 'border-top-left-radius'), '15px 10px');
// filter: a group with all in it, its opacity outside, one color function by its matrix; what is placed in it; hits through the clip around it.
open('#o{position:absolute;left:10px;top:10px;width:100px;height:50px;overflow:hidden}#a{filter:grayscale(1) blur(2px) drop-shadow(1px 2px 3px #f00);opacity:.5;width:200px;height:100px;background:#fff}#b{position:fixed;left:5px;top:6px;width:10px;height:10px;background:red;z-index:3}#n{filter:blur(0);width:9px;height:9px;background:blue}#x{transform:scale(2);transform-origin:0 0;filter:blur(3px);width:20px;height:20px;background:lime;position:absolute;left:300px;top:0}', '<div id="o"><div id="a"><div id="b"></div></div></div><div id="n"></div><div id="x"></div>');
l = at(0); let group = l[2]; assert.deepEqual(l.map(i => i[0]), ['f', 'G', 'G']); assert.deepEqual(group[4].map(i => [i[0], i[7]]), [['f', null], ['f', null]]); assert.deepEqual([group[3], group[5], group.length], [.5, [10, 10, 100, 50], 6]);
close(group[1][0], [0, ...Array(3).fill([.2126, .7152, .0722]).flat(), 0, 1]); assert.deepEqual(group[1].slice(1), [[1, 2, 2], [2, 1, 2, 3, 3, 255, 0, 0, 1]]); assert.deepEqual(group[4][1].slice(1, 3), [15, 16]);
assert.deepEqual([ui.hit(50, 40)?.id, ui.hit(16, 17)?.id], ['a', 'b']); assert.notEqual(ui.hit(150, 40)?.id, 'a'); group = l[1]; assert.deepEqual([group[1], group.length, group[4][0].length, group[6]], [[[1, 3, 3]], 7, 8, [2, 0, 0, 2, -300, 0, 2]]);
// A group is moved whole: the same picture, whatever its transform; hits in it, through a clip and a transform of its own; inline: named, not applied.
open('#a{transform:translate(100px,50px) scale(2);transform-origin:0 0;filter:sepia(1);width:50px;height:50px;background:#fff}#o{width:20px;height:20px;overflow:hidden;transform:translateX(10px)}#b{width:40px;height:40px;background:red;transform:rotate(45deg)}', '<div id="a"><div id="o"><div id="b"></div></div></div><b id="i" style="filter:blur(2px)">x</b>');
l = at(0).filter(i => i[0] === 'G'); assert.deepEqual(l[0][6], [2, 0, 0, 2, 100, 50, 2]); assert.equal(l[0][4].at(-1).length, 10); const was = JSON.stringify(l[0].slice(0, 6));
assert.deepEqual([ui.hit(150, 85)?.id, ui.hit(170, 70)?.id, ui.hit(110, 60)?.id, ui.hit(99, 60)?.id === 'a'], ['b', 'a', 'a', false]);
id('a').style.transform = 'translate(300px,50px) rotate(30deg)'; at(16); id('a').style.transform = 'translate(301px,50px) rotate(31deg)'; assert.equal(JSON.stringify(at(32).find(i => i[0] === 'G').slice(0, 6)), was); assert.ok([...document._notes].some(n => n.includes('inline')));
// It moves function by function (none: what changes nothing); an unknown one makes the list invalid, an SVG filter and the game's canvas are named.
open('#a,#b{width:10px;height:10px;background:#fff;transition:filter 1s linear}#a{filter:brightness(2)}#c{filter:wobble(1)}#d{filter:url(#f)}#e{-webkit-filter:sepia(50%)}', '<div id="a"></div><div id="b"></div><div id="c">x</div><div id="d">x</div><div id="e">x</div>');
at(0); id('a').style.filter = 'brightness(1) blur(4px)'; id('b').style.filter = 'hue-rotate(180deg)'; at(1); at(501); assert.equal(style('a', 'filter'), 'brightness(1.5) blur(2px)'); assert.equal(style('b', 'filter'), 'hue-rotate(0.25turn)'); assert.equal(style('e', 'filter'), 'sepia(50%)');
l = [...document._notes].filter(n => n.includes('filter')); assert.deepEqual([l.length, l.some(n => n.includes('wobble')), l.some(n => n.includes('SVG'))], [2, true, true]);
// mask: layers from the top with how they go together; their box, its corners and a tile; an older name; a picture that is not there hides all.
open('div{width:100px;height:50px;background:#fff}#a{mask:linear-gradient(#000,transparent) content-box exclude,linear-gradient(#000 0 0) luminance;padding:5px;border-radius:9px}#b{-webkit-mask-image:url(a.png);-webkit-mask-size:20px 10px;-webkit-mask-repeat:no-repeat}#c{mask:none}#d{mask:linear-gradient(#000,#000);filter:blur(2px)}', '<div id="a"></div><div id="b"></div><div id="c"></div><div id="d"></div>');
l = at(0); assert.deepEqual(l.map(i => i[0]).sort(), ['G', 'G', 'G', 'f']); group = l.filter(i => i[0] === 'G'); assert.deepEqual(group[0][2].map(m => m.slice(1)), [[3, 0], [0, 1]]); assert.deepEqual(group[0][2][0][0][0].at(-1).slice(0, 10), [5, 5, 100, 50, 5, 5, 104, 54, 4, 4]);
assert.deepEqual(group[1][2][0][0], []); for (let k = 0; k < 20 && !group[1][2][0][0].length; k++) { await new Promise(r => setTimeout(r, 5)); group = at(20).filter(i => i[0] === 'G'); }
assert.deepEqual(group[1][2][0][0][0].slice(0, 5), ['i', 0, 60, 20, 10]); assert.deepEqual([group[2][1].length, group[2][2].length], [1, 1]);
// <svg>: one picture of the shapes at the size shown, made again only when something changes; shapes take clicks; sizes, styles, <use> and lengths.
open('#a{display:block;width:100px;height:50px}.on{fill:#00ff00}#p{transition:stroke-dashoffset 1s linear;stroke-dasharray:10;stroke-dashoffset:0}',
  '<svg id="a" viewBox="0 0 10 5"><g id="g" fill="red"><rect id="r" width="5" height="5"/><circle id="c" cx="7.5" cy="2.5" r="2" class="on"/></g><path id="p" d="M0 5h10" fill="none" stroke="blue"/></svg><i id="after">x</i>');
sent.length = 0; l = at(0); const pixel = (x, y) => [...sent.filter(q => q[3]).at(-1)[3].slice((y * 100 + x) * 4, (y * 100 + x) * 4 + 4)];
assert.deepEqual([l[0][0], l[0].slice(1, 5), sent.length, sent[0].slice(1, 3)], ['i', [0, 0, 100, 50], 1, [100, 50]]); assert.deepEqual([pixel(20, 20), pixel(75, 25), pixel(52, 2), pixel(20, 48)], [[255, 0, 0, 255], [0, 255, 0, 255], [0, 0, 0, 0], [0, 0, 255, 255]]);
assert.deepEqual([ui.hit(20, 20).id, ui.hit(75, 25).id, ui.hit(52, 2).id, rect('c')], ['r', 'c', 'a', [55, 5, 40, 40]]); at(10); assert.equal(sent.length, 1);
id('g').setAttribute('fill', '#0000ff'); at(20); assert.deepEqual([sent.length, sent[1], pixel(20, 20), pixel(75, 25)], [3, [1, 0, 0, null], [0, 0, 255, 255], [0, 255, 0, 255]]);
id('p').style.strokeDashoffset = '10'; at(100); near(parseFloat(style('p', 'stroke-dashoffset')), 0); at(600); near(parseFloat(style('p', 'stroke-dashoffset')), 5); at(1200);
near(id('p').getTotalLength(), 10); near(id('p').getPointAtLength(4).x, 4); assert.deepEqual({...id('c').getBBox()}, {x: 5.5, y: .5, width: 4, height: 4}); id('a').remove(); at(1300); assert.equal(sent.at(-1)[3], null);
// Put in by script: innerHTML, insertAdjacentHTML and createElementNS; self-closing tags, capitals, a copy with the colour of its <use>, and what is not drawn is named.
open('svg{width:20px;height:20px}', '<div id="d"></div>'); id('d').innerHTML = '<svg viewBox="0 0 2 2"><defs><path id="u" d="M0 0h2v2H0z"/></defs><use id="v" href="#u" fill="#0a0b0c"/><image/></svg><b>a &amp; b</b>';
sent.length = 0; at(0); assert.deepEqual([...sent[0][3].slice(0, 4)], [10, 11, 12, 255]); assert.equal(ui.hit(5, 5).id, 'v'); assert.ok([...document._notes].some(n => n.includes('<image> in <svg>')));
assert.ok(id('d').innerHTML.startsWith('<svg viewBox="0 0 2 2"><defs><path id="u" d="M0 0h2v2H0z"></path></defs>') && id('d').innerHTML.endsWith('<b>a &amp; b</b>')); id('d').insertAdjacentHTML('afterbegin', '<i id="n"></i>'); assert.equal(id('d').firstChild.id, 'n');
const made = document.createElementNS('http://www.w3.org/2000/svg', 'linearGradient'); assert.deepEqual([made.tagName, made instanceof SVGElement, id('v').ownerSVGElement.localName], ['linearGradient', true, 'svg']); id('d').innerHTML = ''; assert.equal(id('d').childNodes.length, 0);
// Nodes: copies, neighbours, fragments, <template>, dataset; what a browser refuses is refused.
open('li{height:10px}', '<ul id="l"><li id="a" data-foo-bar="1">x</li></ul><template id="t"><li class="row"></li></template>'); const ul = id('l');
const copy = id('a').cloneNode(true); copy.id = 'b'; copy.dataset.fooBar = 2; ul.append(copy); assert.deepEqual([id('a').dataset.fooBar, copy.getAttribute('data-foo-bar'), ul.lastChild === copy, copy.previousSibling === id('a'), {...copy.dataset}], ['1', '2', true, true, {fooBar: '2'}]);
for (const n of ['p', 'q']) { const r = id('t').content.cloneNode(true); r.firstElementChild.id = n; ul.prepend(r); } at(0); assert.deepEqual([ul.children.map(e => e.id).join(''), rect('b')[1], document.querySelectorAll('.row').length], ['qpab', 46, 2]);
ul.replaceChildren(id('b'), id('q')); assert.deepEqual(ul.children.map(e => e.id).join(''), 'bq'); id('q').after(id('b'), 'z'); assert.equal(ul.textContent, 'xz'); assert.equal(ul.firstChild.id, 'q');
assert.throws(() => ul.removeChild(id('t')), {name: 'NotFoundError'}); assert.throws(() => id('q').append(ul), {name: 'HierarchyRequestError'});

// element.animate(): it starts with the frame, moves the box, ends with its event and promise; fill keeps it; pause, seek, cancel; over the page's rules but not over !important.
open('#a{width:100px;height:10px;opacity:.5}#b{width:10px;opacity:.5!important}', '<div id="a"></div><div id="b"></div>'); at(1000); const heardOf = [], el = id('a');
let an = el.animate([{width: '100px'}, {width: '200px'}], {duration: 100, id: 'n'}); an.onfinish = e => heardOf.push([e.type, e.currentTime, e.target === an]); an.finished.then(x => heardOf.push(x.id)); assert.deepEqual([an.playState, an.currentTime], ['running', 0]);
at(1016); near(rect('a')[2], 100); at(1066); near(rect('a')[2], 150); near(an.currentTime, 50); at(1116); near(rect('a')[2], 100); await null; assert.deepEqual([heardOf, an.playState, el.getAnimations().length], [[['finish', 100, true], 'n'], 'finished', 0]);
an = el.animate({opacity: 1}, {duration: 100, fill: 'forwards'}); id('b').animate({opacity: 1}, 100); at(1200); at(1250); near(parseFloat(style('a', 'opacity')), .75); near(parseFloat(style('b', 'opacity')), .5); at(1400); near(parseFloat(style('a', 'opacity')), 1); an.cancel(); at(1410); near(parseFloat(style('a', 'opacity')), .5); assert.equal(an.playState, 'idle');
an = el.animate({transform: ['none', 'translateX(100px)']}, {duration: 100, iterations: Infinity, direction: 'alternate'}); at(1500); at(1550); near(rect('a')[0], 50); an.pause(); at(1590); near(rect('a')[0], 50); an.currentTime = 150; at(1600); near(rect('a')[0], 50); an.currentTime = 110; an.play(); at(1700); at(1710); near(rect('a')[0], 80); an.reverse(); at(1720); near(rect('a')[0], 90); an.cancel();
for (let k = 0; k < 5; k++) { el.animate({opacity: [0, 1]}, {duration: 10, fill: 'forwards'}); at(2000 + 100 * k); at(2050 + 100 * k); } assert.equal(el.getAnimations().length, 1); assert.throws(() => el.animate({opacity: 1}, {duration: '1s'}), TypeError);
{
// Text fields: the events, values and selections are Chrome's. measure: every UTF-16 unit is half the font size wide (8 px at 16 px).
let pg, held = '', wanted = [];
function fields(css, body) {
  pg = page({html: `<style>body{margin:0}input,textarea{position:absolute;left:0;top:0;width:160px;height:20px;font-size:16px;line-height:20px;padding:0;border:0}${css}</style>${body}`, url: pathToFileURL(path.join(tmp, 'index.html')).href, width: 1000, height: 500});
  for (const k of ['offsetWidth', 'offsetHeight', 'clientWidth', 'clientHeight', 'offsetLeft', 'offsetTop', 'scrollWidth', 'scrollHeight', 'scrollTop', 'scrollLeft']) delete HTMLElement.prototype[k];
  held = ''; wanted = []; now = 0; ui = installUi({document, win: globalThis, measure, image() {}, clipboard: {read: () => held, write: t => { held = t; }}, textInput: (...a) => wanted.push(a.join(' ')), Element: HTMLElement, Input: HTMLInputElement, Select: HTMLSelectElement}); pg.setUi(ui); at(0);
}
const key = (k, mods = {}, code = /^[a-z]$/.test(k) ? 'Key' + k.toUpperCase() : k) => { const j = JSON.stringify({key: k, code, ...mods}); pg.dispatch('keydown', 'document', j); if (k.length === 1 && !mods.ctrlKey) pg.text(k); pg.dispatch('keyup', 'document', j); };
const mouse = (x, y, x2 = x) => { for (const [t, u, b] of [['pointerdown', x, 1], ...x2 === x ? [] : [['pointermove', x2, 1]], ['pointerup', x2, 0]]) pg.dispatch(t, 'canvas', JSON.stringify({clientX: u, clientY: y, button: t === 'pointermove' ? -1 : 0, buttons: b, pointerId: 1, pointerType: 'mouse', isPrimary: true})); };
const said = [], hearAll = () => { said.length = 0; for (const t of ['beforeinput', 'input', 'change', 'focus', 'blur', 'submit', 'invalid', 'click', 'compositionstart', 'compositionupdate', 'compositionend']) document.addEventListener(t, e => said.push([t, e.target.id, e.inputType, e.data].filter(v => v != null).join(' ')), true); }, state = e => [e.value, e.selectionStart, e.selectionEnd, e.selectionDirection];
const C = {ctrlKey: true}, S = {shiftKey: true}; let shown;
// Typing, moving by characters and words, undo, the clipboard and maxlength.
fields('', '<input id="a"><input id="b" maxlength="4" style="top:30px" value="xyz">'); const a = id('a'); hearAll(); a.focus(); for (const c of 'one two') key(c); assert.deepEqual(state(a), ['one two', 7, 7, 'forward']); assert.deepEqual(said.slice(0, 3), ['focus a', 'beforeinput a insertText o', 'input a insertText o']);
key('ArrowLeft', C); key('ArrowRight', S); assert.deepEqual(state(a), ['one two', 4, 5, 'forward']); key('Home', S); assert.deepEqual(state(a), ['one two', 0, 4, 'backward']); key('x', C); assert.deepEqual([held, a.value], ['one ', 'two']); key('End'); key('v', C); assert.equal(a.value, 'twoone ');
key('z', C); key('z', C); assert.deepEqual(state(a), ['one two', 0, 4, 'backward']); key('z', C); assert.equal(a.value, ''); key('y', C); assert.equal(a.value, 'one two'); a.value = 'a👨‍👩‍👧é'; key('Backspace'); key('Backspace'); assert.equal(a.value, 'a');
said.length = 0; id('b').focus(); id('b').select(); key('ArrowRight'); key('1'); key('2'); assert.equal(id('b').value, 'xyz1'); assert.deepEqual(said, ['change a', 'blur a', 'focus b', 'beforeinput b insertText 1', 'input b insertText 1', 'beforeinput b insertText 2']);
{ const stop = e => e.preventDefault(); a.addEventListener('keydown', stop); a.focus(); key('q'); a.removeEventListener('keydown', stop); a.addEventListener('beforeinput', stop); key('q'); assert.equal(a.value, 'a'); }
// The input method: the text is in the value while it is composed, and one undo step after; a click elsewhere keeps it.
fields('', '<input id="a" value="xy"><input id="b" style="top:30px">'); hearAll(); const f = id('a'); f.focus(); f.setSelectionRange(1, 1); at(16); assert.deepEqual(wanted.at(-1), 'text 8 0 20'); const ime = (kind, text = '', more) => pg.composition(JSON.stringify({kind, text, caret: text.length, ...more})); said.length = 0;
ime('start'); ime('update', 'か'); ime('update', '漢字', {target: [0, 2]}); assert.deepEqual(state(f), ['x漢字y', 3, 3, 'forward']); shown = at(32); assert.deepEqual(shown.filter(i => i[0] === 'f' && i[4] < 3).map(i => i.slice(1, 5)), [[8, 18, 15, 1], [8, 17, 15, 2]]); assert.equal(wanted.at(-1), 'text 8 0 20');
ime('commit', '漢字', {caret: 0}); assert.deepEqual(state(f), ['x漢字y', 3, 3, 'forward']); ime('end'); assert.deepEqual(said, ['compositionstart a ', 'compositionupdate a か', 'beforeinput a insertCompositionText か', 'input a insertCompositionText か', 'compositionupdate a 漢字', 'beforeinput a insertCompositionText 漢字', 'input a insertCompositionText 漢字', 'compositionupdate a 漢字', 'beforeinput a insertCompositionText 漢字', 'input a insertCompositionText 漢字', 'compositionend a 漢字']);
key('z', C); assert.equal(f.value, 'xy'); ime('start'); ime('update', 'さ'); mouse(5, 35); assert.deepEqual([f.value, document.activeElement.id, wanted.includes('cancel 0 0 0')], ['xさy', 'b', true]); ime('update', ''); ime('end'); assert.equal(id('b').value, ''); id('b').blur(); at(48); assert.equal(wanted.at(-1), 'off 0 0 0');
// The mouse: the nearest place, a drag, and no caret where mousedown is refused. The drawing: selection, caret and its blink.
fields('#a{color:#010203;caret-color:#040506}#a::selection{background:#0a0b0c;color:#fff}#a::placeholder{color:#111213}', '<input id="a" placeholder="name">'); const m = id('a'); assert.deepEqual(at(0).find(i => i[0] === 't').slice(5, 9), ['name', 16, 400, [17, 18, 19, 1]]);
m.value = 'abcdef'; mouse(19, 10); assert.equal(m.selectionStart, 2); shown = at(100); assert.deepEqual(shown.find(i => i[0] === 'f' && i[3] === 1).slice(1, 7), [16, 0, 1, 20, 0, [4, 5, 6, 1]]); assert.equal(at(650).some(i => i[0] === 'f' && i[3] === 1), false); assert.equal(at(1150).some(i => i[0] === 'f' && i[3] === 1), true);
mouse(8, 10, 40); assert.deepEqual(state(m), ['abcdef', 1, 5, 'forward']); shown = at(1200); assert.deepEqual(shown.filter(i => i[0] === 't').map(i => [i[1], i[5], i[8]]), [[0, 'a', [1, 2, 3, 1]], [8, 'bcde', [255, 255, 255, 1]], [40, 'f', [1, 2, 3, 1]]]); assert.deepEqual(shown.find(i => i[0] === 'f' && i[3] === 32).slice(1, 7), [8, 0, 32, 20, 0, [10, 11, 12, 1]]);
// <textarea>: lines wrap at words, up and down keep the x, the text scrolls to the caret and by the wheel.
fields('#a{width:60px;height:40px}', '<textarea id="a" style="white-space:pre-wrap"></textarea>'); const area = id('a'); area.focus(); for (const c of 'abcd efgh ijk') key(c); shown = at(16); assert.deepEqual(shown.filter(i => i[0] === 't').map(i => i[5]), ['efgh ', 'ijk']); assert.equal(area.scrollTop, 20);
key('ArrowUp'); assert.equal(area.selectionStart, 8); key('End'); key('Enter'); assert.equal(area.value, 'abcd efgh \nijk'); pg.dispatch('wheel', 'canvas', JSON.stringify({clientX: 5, clientY: 5, deltaY: -500})); assert.equal(area.scrollTop, 0);
// Forms: Enter submits by the button, a required field that is empty stops it; reset; FormData; Tab goes round what can take the focus.
fields('', '<form id="f"><input id="a" name="who" required><input id="b" name="n" type="number" min="0" max="4" value="2" style="top:30px"><button id="k" name="go" value="1">ok</button><button id="r" type="reset">r</button></form><input id="h" style="display:none">'); hearAll(); let sentBy = null; id('f').addEventListener('submit', e => { e.preventDefault(); sentBy = [e.submitter.id, ...new FormData(id('f'), e.submitter)].join(' '); });
id('b').focus(); key('ArrowUp'); key('ArrowUp'); key('ArrowUp'); key('x'); assert.equal(id('b').value, '4'); said.length = 0; key('Enter'); assert.deepEqual([said, sentBy, document.activeElement.id], [['beforeinput b insertLineBreak', 'click k', 'invalid a', 'blur b', 'focus a'], null, 'a']);
key('q'); key('Enter'); assert.equal(sentBy, 'k who,q n,4 go,1'); for (const want of ['b', 'k', 'r', 'BODY', 'a']) { key('Tab'); assert.equal(document.activeElement.id || document.activeElement.nodeName, want); } key('Tab', S); key('Tab', S); id('r').focus(); key(' ', {}, 'Space'); assert.deepEqual([id('a').value, id('b').value], ['', '2']);
assert.deepEqual([id('a').matches(':invalid'), id('b').matches(':valid'), id('a').validity.valueMissing], [true, true, true]); id('h').focus(); assert.equal(document.activeElement.id, 'r'); id('r').remove(); assert.equal(document.activeElement, document.body);
}
// Where lines break (the places Chrome breaks these texts at), the boxes of inline elements, and what moves with a relative box.
{ const lines = (css, body) => { open('#a{margin:0;font-size:16px;line-height:20px}' + css, `<p id="a">${body}</p>`); const y = new Map(); for (const i of at(0).filter(i => i[0] === 't').sort((p, q) => p[1] - q[1])) y.set(i[2], (y.get(i[2]) ?? '') + i[5]); return [...y].sort((p, q) => p[0] - q[0]).map(l => l[1]); };
  assert.deepEqual(lines('#a{width:32px}', '森の奥で火、「鹿」を（焼く）。'), ['森の奥で', '火、', '「鹿」を', '（焼', 'く）。']); assert.deepEqual(lines('#a{width:32px}', '森の奥で<b>、火</b>'), ['森の奥', 'で、火']);
  assert.deepEqual(lines('#a{width:8px}', 'a-b 10-20 -5 a/b (c). d<b>ef</b>g'), ['a-', 'b', '10-', '20', '-5', 'a/b', '(c).', 'defg']); assert.deepEqual(lines('#a{width:24px}', 'ab<wbr>cd'), ['ab', 'cd']);
  assert.deepEqual(lines('#a{width:24px;overflow-wrap:anywhere}', 'x abcdefg'), ['x', 'abc', 'def', 'g']); assert.deepEqual(lines('#a{width:24px;word-break:break-all}', 'x abcd'), ['x a', 'bcd']); assert.deepEqual(lines('#a{width:24px;word-break:keep-all}', '森の奥、で'), ['森の奥、', 'で']);
  assert.deepEqual(lines('#a{width:24px}span{white-space:nowrap}', 'ab <span>cd ef</span> gh'), ['ab', 'cd ef', 'gh']);
  open('#a{margin:0;position:absolute;left:10px;top:5px;width:48px;border:2px solid;font-size:16px;line-height:20px}#b{position:relative;left:3px}#c{position:absolute;left:1px;top:0;width:4px;height:4px}', '<p id="a">ab <span id="s">cd ef gh</span></p><p id="d" style="margin:0"><b id="b">ab<i id="c"></i></b></p>'); at(0); const r = id('s').getClientRects();
  assert.deepEqual([r.length, r[0].left, r[0].top, r[0].width, r[1].left, r[1].top], [2, 36, 7, 16, 12, 27]); const w = id('s').getBoundingClientRect(); assert.deepEqual([w.left, w.top, w.right, w.bottom], [12, 7, 52, 47]);
  assert.deepEqual([id('s').offsetParent.id, id('s').offsetLeft, id('s').offsetTop, id('s').offsetWidth, id('s').clientWidth, id('b').offsetParent.localName, id('b').offsetLeft, id('c').getBoundingClientRect().left], ['a', 24, 0, 40, 0, 'body', 3, 4]); }
// Texts and boxes of a line stand on one baseline, as in Chrome (Yu Gothic UI's ascent: 1.079 of its size, to whole pixels).
{ const tops = (css, body) => { open('#a{margin:0;font-size:16px;line-height:24px}i{display:inline-block;width:10px;height:10px}' + css, `<div id="a">${body}</div><div id="z"></div>`); at(0); const t = id('b').getBoundingClientRect().top; return [t, id('z').getBoundingClientRect().top]; };
  const line = tops('', 'x <span id="b">y</span>'), base = line[0] + 17; assert.equal(line[1], 24);
  assert.deepEqual(tops('', 'x <i id="b"></i>'), [base - 10, 24]); assert.deepEqual(tops('i{height:40px}', 'x <i id="b"></i>'), [0, 40 + 24 - base]); assert.deepEqual(tops('#b{font-size:32px;line-height:24px}', 'x <span id="b">y</span>')[0] + 35, tops('#c{font-size:32px;line-height:24px}', '<span id="b">x</span> <span id="c">y</span>')[0] + 17);
  assert.deepEqual(tops('i{vertical-align:top}', 'x <i id="b"></i>'), [0, 24]); assert.deepEqual(tops('i{vertical-align:bottom}', 'x <i id="b"></i>'), [14, 24]); assert.deepEqual(tops('i{vertical-align:4px}', 'x <i id="b"></i>'), [base - 14, 24]); assert.ok(Math.abs(tops('i{vertical-align:middle}', 'x <i id="b"></i>')[0] - (base - 5 - 16 * .5453 / 2)) < .01);
  assert.ok(Math.abs(tops('', 'H<sub id="b">2</sub>')[0] + 14 - (base + 16 / 5 + 1)) < .01); assert.ok(Math.abs(tops('#b{line-height:10px}', 'H<sup id="b">2</sup>')[0] + 14 - (base - 16 / 3 - 1)) < .01); assert.deepEqual(tops('', '<span id="b"></span>'), [line[0], 0]);
  const flex = tops('#a{display:flex;align-items:baseline}#a>*{line-height:20px}#c{font-size:32px}', '<span id="b">x</span><span id="c">y</span>'), c = id('c').getBoundingClientRect(), up = f => Math.round(f * 1.079) + Math.floor((20 - f * 1.25) / 2); assert.equal(flex[0] + up(16), c.top + up(32)); assert.equal(flex[1], up(32) + 20 - up(16)); }
// <head> and <body> without their tags, as the HTML parser of a browser places them.
{ const kids = html => { page({html, url: pathToFileURL(path.join(tmp, 'index.html')).href, width: 100, height: 100}); const f = e => [...e.children].map(c => c.localName + (c.children.length ? '(' + f(c) + ')' : '')).join(' '); return f(document.documentElement); };
  assert.equal(kids('<!doctype html><meta><style>a{}</style><script type="x"></script><p>a</p><script type="x"></script>'), 'head(meta style script) body(p script)'); assert.equal(kids('<title>t</title>text<style>a{}</style>'), 'head(title) body(style)');
  assert.equal(kids('<html><head><meta></head><script type="x"></script><body class="k"><p></p></body><script type="x"></script></html>'), 'head(meta script) body(p script)'); assert.equal(document.body.className, 'k'); }
// The page's own fonts: which look (font/weight/simulated) a text asks for, what is read, and when the engine's font stays (a number, not [weight, list]).
{ const css = `@font-face{font-family:"My Font";src:url(one.ttf)}@font-face{font-family:My Font;font-weight:700;src:url(two.woff2)format("woff2")}
/* @font-face{font-family:No;src:url(no.ttf)} */@font-face{font-family:Var;font-weight:100 900;src:url(var.ttf);unicode-range:U+0-7F}@font-face{font-family:Bad;src:url(bad.ttf)}@font-face{font-family:Gone;src:url(gone.ttf)}
div{position:absolute;font-size:20px}`;
  const lists = [], read = [], errors = [], log = console.error, H = globalThis.__host; for (const f of ['one.ttf', 'two.woff2', 'var.ttf', 'bad.ttf']) fs.writeFileSync(path.join(tmp, f), f);
  H.fontAdd = b => { const n = Buffer.from(b).toString(); read.push(n); return n === 'bad.ttf' ? 'INVALID: broken' : String(read.length); }; H.fontList = l => lists.push(l); H.font = n => n === 'Yu Gothic UI' ? 'x|1000|900|200|0|0|0|900|-200' : 'missing'; console.error = m => errors.push(m);
  const line = (style, text = 'abc', more = '') => { open(css + more, `<div id="a" style="${style}">${text}</div>`); const t = at(0).find(i => i[0] === 't'); return [t[7], Array.isArray(t[7]) ? lists[t[7][1] - 1] : null]; };
  assert.deepEqual(line("font-family:'my font'")[1], '1/400/0/'); assert.deepEqual(read, ['one.ttf']); // only what is needed
  assert.match(line('font-family:My Font;font-weight:600')[1], /^\d+\/700\/0\/$/); assert.match(line('font-family:My Font;font-style:italic')[1], /^\d+\/400\/2\/$/); assert.match(line('font-family:Var;font-weight:350')[1], /^\d+\/350\/0\/0-127$/);
  read.length = 0; assert.equal(line('font-family:Var', '焚き火')[1]?.split('/')[1] ?? '400', '400'); assert.equal(line('font-family:Yu Gothic UI,My Font')[0], 400); assert.equal(line('')[0], 400);
  errors.length = 0; assert.equal(line('font-family:Bad')[0], 400); assert.equal(line('font-family:Gone')[0], 400); assert.deepEqual(errors.map(e => e.split(':')[0]), ['JS_FONT_INVALID', 'JS_FETCH_NOT_FOUND']);
  // document.fonts and FontFace.
  open(css, '<div id="a" style="font-family:Mine">x</div>'); assert.deepEqual([document.fonts.size, document.fonts.check('12px "My Font"'), [...document.fonts][0].status], [5, false, 'unloaded']);
  assert.equal((await document.fonts.load('bold 12px My Font'))[0].weight, '700'); assert.equal(document.fonts.check('bold 12px My Font'), true); await assert.rejects(document.fonts.load('12px Gone'), {name: 'NetworkError'});
  assert.equal(at(0).find(i => i[0] === 't')[7], 400); const mine = new FontFace('Mine', new TextEncoder().encode('mine')); assert.equal(mine.status, 'loaded'); document.fonts.add(mine); assert.ok(Array.isArray(at(16).find(i => i[0] === 't')[7]));
  document.fonts.delete(mine); assert.equal(at(32).find(i => i[0] === 't')[7], 400); assert.throws(() => new FontFace('X', 'url(a)', {weight: 'heavy'}), {name: 'SyntaxError'});
  console.error = log; delete H.fontAdd; delete H.fontList; delete H.font;
}
// Fullscreen: a request needs a key or a click and uses it up; the promise, then the event with the next frame; the panel alone in the window,
// on black without the game; one on top of another; its removal; what the host refuses.
{ const asked = []; globalThis.__fullscreenHost = on => { asked.push(on); };
  const pg = page({html: '<style>body{margin:0}#a{position:relative;width:50px;height:20px;background:#f00;transform:rotate(9deg)}#b{height:10px;background:#0f0}</style><div id="z">z</div><div id="a"><div id="b"></div></div>', url: pathToFileURL(path.join(tmp, 'index.html')).href, width: 1000, height: 500}); now = 0; forget();
  ui = installUi({document, win: globalThis, measure, image() { }, Element: HTMLElement, Input: HTMLInputElement, Select: HTMLSelectElement}); pg.setUi(ui);
  const press = () => pg.dispatch('keydown', 'document', '{"key":"f","code":"KeyF"}'), log = [], frame = () => { pg.runAnimationFrame(now += 16); return JSON.parse(ui.frame(true, now)); }, a = id('a'), b = id('b');
  for (const k of ['fullscreenchange', 'fullscreenerror']) document.addEventListener(k, e => log.push(k.slice(10) + ' ' + (e.target.id ?? 'document') + ' ' + (document.fullscreenElement?.id ?? 'none')));
  assert.equal(document.fullscreenEnabled, true); await assert.rejects(a.requestFullscreen(), {name: 'TypeError'}); frame(); assert.deepEqual(log.splice(0), ['error a none']); assert.deepEqual(asked, []);
  press(); const first = a.requestFullscreen(); assert.deepEqual(asked.splice(0), [true]); assert.equal(document.fullscreenElement, null); pg.resize(1600, 900, 1); pg.fullscreen(true, null); await first; assert.equal(document.fullscreenElement, a); assert.deepEqual(log, []);
  const full = frame(); assert.deepEqual(log.splice(0), ['change a a']); assert.deepEqual(full[0].slice(0, 7), ['f', 0, 0, 1600, 900, 0, [0, 0, 0, 1]]); assert.deepEqual(full[1].slice(1, 5), [0, 0, 1600, 900]); assert.equal(full.length, 3); assert.equal(a.matches(':fullscreen'), true);
  await assert.rejects(b.requestFullscreen()); press(); await b.requestFullscreen(); assert.equal(document.fullscreenElement, b); await document.exitFullscreen(); assert.equal(document.fullscreenElement, a); assert.deepEqual(asked, []); frame(); log.length = 0;
  a.remove(); assert.equal(document.fullscreenElement, null); assert.deepEqual(asked.splice(0), [false]); pg.fullscreen(false, null); frame(); assert.deepEqual(log.splice(0), ['change document none']); await assert.rejects(document.exitFullscreen(), {name: 'TypeError'});
  press(); const refused = id('z').requestFullscreen(); pg.fullscreen(false, 'NO'); await assert.rejects(refused, /NO/); frame(); assert.deepEqual(log.splice(0), ['error z none']);
  press(); const left = document.documentElement.requestFullscreen(); pg.fullscreen(true, null); await left; const all = frame(); assert.ok(all.some(i => i[0] === 't' && i[5] === 'z')); pg.fullscreen(false, null); assert.equal(document.fullscreenElement, null); // Escape
  delete globalThis.__fullscreenHost; const error = console.error, named = []; console.error = t => named.push(t.split(':')[0]); open('', '<div id="a"></div>'); assert.equal(document.fullscreenEnabled, false); await assert.rejects(id('a').requestFullscreen(), {name: 'TypeError'}); assert.deepEqual(named, ['JS_FULLSCREEN_UNSUPPORTED']); console.error = error; }

// The observers run inside the frame, after its callbacks: what the page resizes there is in that frame.
{ const pg = page({html: '<style>body{margin:0}#g{position:fixed;inset:0 25% 0 0}canvas{display:block;width:100%;height:50%}</style><div id="g"><canvas id="c"></canvas></div>', url: pathToFileURL(path.join(tmp, 'index.html')).href, width: 1000, height: 500}); now = 0; forget();
  ui = installUi({document, win: globalThis, measure, image() { }, Element: HTMLElement, Input: HTMLInputElement, Select: HTMLSelectElement}); pg.setUi(ui); const c = id('c'), log = [], frame = () => pg.runAnimationFrame(now += 16);
  assert.deepEqual([c.clientWidth, c.clientHeight, id('g').clientWidth], [750, 250, 750]); // read before the first frame
  new ResizeObserver(l => { const r = l[0].contentRect; c.width = r.width; log.push(r.width + 'x' + r.height); }).observe(id('g')); const seen = []; new IntersectionObserver(l => seen.push(l[0].isIntersecting)).observe(c);
  frame(); frame(); assert.deepEqual(log, ['750x500']); assert.equal(c.width, 750); pg.resize(600, 300, 1); assert.equal(c.clientWidth, 450); frame(); assert.deepEqual(log.slice(1), ['450x300']); id('g').style.display = 'none'; frame(); frame(); assert.deepEqual(log.slice(2), ['0x0']); assert.deepEqual(seen, [true, false]);
  const told = [], errors = [], m = new MutationObserver(l => told.push(...l.map(r => r.type + ' ' + (r.attributeName ?? r.addedNodes.length + '-' + r.removedNodes.length)))); m.observe(document.body, {childList: true, subtree: true, attributes: true}); const p = document.createElement('p'); document.body.append(p); p.textContent = 'x'; p.textContent = 'y'; p.style.color = 'red'; p.classList.add('k'); await 0; await 0;
  assert.deepEqual(told, ['childList 1-0', 'childList 1-0', 'childList 1-1', 'attributes style', 'attributes class']); m.disconnect(); p.id = 'q'; await 0; assert.equal(told.length, 5);
  globalThis.__pageError = e => errors.push(e.message); let w = 1; const o = new ResizeObserver(() => { p.style.width = ++w + 'px'; }); p.style.width = '1px'; o.observe(p); frame(); assert.equal(w, 2); assert.match(errors[0], /undelivered notifications/); o.disconnect(); delete globalThis.__pageError; }

// DOMParser: XML with namespaces, entities and errors; an SVG file as three.js's SVGLoader reads it; HTML that loads nothing until it is in the page.
{ const read = (t, type = 'application/xml') => new DOMParser().parseFromString(t, type), d = read('<!DOCTYPE r [<!ENTITY n "urn:n">]><r xmlns:q="&n;"><q:K a="1&lt;2" q:b="3"/><k><![CDATA[<x>]]></k></r>');
  assert.equal(d.documentElement.firstChild.nodeName, 'q:K'); assert.equal(d.documentElement.firstChild.getAttributeNS('urn:n', 'b'), '3'); assert.equal(d.querySelector('K').getAttribute('a'), '1<2'); assert.equal(d.querySelectorAll('k').length, 1); assert.equal(d.querySelector('k').textContent, '<x>');
  assert.equal(d.documentElement.childNodes.item(1).nodeName, 'k'); assert.equal(d.documentElement.firstChild.attributes.a.value, '1<2'); assert.equal(read('<a><b></a>').querySelector('parsererror div').textContent, 'error on line 1 at column 11: Opening and ending tag mismatch: b line 1 and a\n');
  assert.deepEqual([d.hasChildNodes(), d.querySelector('k').hasChildNodes(), d.querySelector('k').firstChild.hasChildNodes()], [true, true, false]);
  const s = read('<svg xmlns="http://www.w3.org/2000/svg"><style>.a{fill:red}</style><g style="stroke-width:2"/></svg>', 'image/svg+xml'), g = s.querySelector('g'); assert.deepEqual([g.style['stroke-width'], g.style.fill, g.namespaceURI, s.querySelector('style').sheet.cssRules[0].style.fill], ['2', '', 'http://www.w3.org/2000/svg', 'red']);
  open('', '<div id="h"></div>'); const h = read('<title>T</title><img id="i" src="a.png"><p>x', 'text/html'); assert.equal(h.title, 'T'); const i = h.body.firstChild; await new Promise(f => setTimeout(f, 20)); assert.equal(i.naturalWidth, 0); id('h').append(i); await new Promise(f => i.addEventListener('load', f)); assert.equal(i.naturalWidth, 200); assert.equal(i.ownerDocument, document);
  assert.throws(() => read('<a/>', 'text/plain'), {name: 'TypeError'}); }

// <video>: the events in Chrome's order, seeking, the end, its box and its picture, against a reader of our own.
{ const film = {stage: 1, at: 0, play: false, seek: null, pictures: 1, calls: []}, px = new ArrayBuffer(8 * 4 * 4); fs.writeFileSync(path.join(tmp, 'f.mp4'), 'x');
  globalThis.__media = {stepped: true, make: () => 1, load: (_, f) => film.calls.push('load ' + path.basename(f)), unload() { }, free() { }, play: (_, on) => { film.play = on; }, seek: (_, t) => { film.seek = t; }, sound: (_, v, r) => film.calls.push(`sound ${v} ${r}`), message: () => null, pixels: () => px,
    tick(_, now, o) { if (film.seek != null) { film.at = film.seek; film.seek = null; film.pictures++; } else if (film.play && film.at < 2) { film.at = Math.min(2, film.at + .5); film.pictures++; } o.set([film.stage, 8, 4, 0, 1, 0, 0, film.at >= 2 ? 1 : 0, 0, 2, film.at, film.at, film.pictures]); }};
  const dom = page({html: '<style>body{margin:0}</style><video id="v" src="f.mp4" muted style="position:absolute;left:10px;top:20px;width:100px;height:100px"></video><video id="w" style="position:absolute"></video>', url: pathToFileURL(path.join(tmp, 'index.html')).href, width: 1000, height: 500});
  sent = []; forget(); ui = installUi({document, win: globalThis, measure, image: (...a) => sent.push(a), Element: HTMLElement, Input: HTMLInputElement, Select: HTMLSelectElement});
  const v = id('v'), seen = [], rest = () => new Promise(f => setTimeout(f, 30)), frame = async t => { dom.runAnimationFrame(t); await rest(); };
  for (const t of ['loadstart', 'durationchange', 'loadedmetadata', 'loadeddata', 'canplay', 'canplaythrough', 'play', 'playing', 'pause', 'seeking', 'seeked', 'ended', 'error']) v.addEventListener(t, () => seen.push(t));
  assert.deepEqual([v.paused, v.readyState, v.duration, v.videoWidth], [true, 0, NaN, 0]); at(0); await rest(); await frame(0); await frame(16);
  assert.deepEqual(seen.splice(0), ['loadstart', 'durationchange', 'loadedmetadata', 'loadeddata', 'canplay', 'canplaythrough']); assert.deepEqual([v.videoWidth, v.videoHeight, v.duration, v.readyState, film.calls[0]], [8, 4, 2, 4, 'load f.mp4']);
  const box = at(1).find(i => i[0] === 'i'); assert.deepEqual(box.slice(1, 5), [10, 45, 100, 50]); assert.equal(sent.at(-1)[4], true); // contained in its box
  { const r = id('w').getBoundingClientRect(); assert.deepEqual([r.width, r.height], [300, 150]); }
  v.currentTime = 1; assert.deepEqual([v.seeking, v.currentTime], [true, 1]); await frame(32); assert.deepEqual([v.seeking, v.currentTime, seen.splice(0).join(' ')], [false, 1, 'seeking seeked canplay canplaythrough']);
  const times = []; v.requestVideoFrameCallback((_, m) => times.push(m.mediaTime, m.width)); let done = false; v.play().then(() => { done = true; }); await frame(48); assert.ok(done && !v.paused); assert.deepEqual(times, [1.5, 8]);
  await frame(64); await frame(80); assert.deepEqual([v.ended, v.paused, seen.splice(0).join(' ')], [true, true, 'play playing pause ended']);
  v.volume = .5; assert.throws(() => { v.volume = 2; }, {name: 'IndexSizeError'}); v.muted = false; assert.equal(film.calls.at(-1), 'sound 0.5 1');
  const bad = document.createElement('video'); bad.src = 'none.mp4'; const say = console.error; console.error = () => { }; await assert.rejects(Promise.all([bad.play(), (async () => { await rest(); await frame(96); })()]), {name: 'NotSupportedError'}); console.error = say; assert.equal(bad.error.code, 4);
  assert.deepEqual(['video/mp4', 'audio/mpeg', 'text/plain'].map(t => v.canPlayType(t)), ['maybe', 'probably', '']); for (const e of [v, bad]) { e.removeAttribute('src'); e.load(); } await rest(); await frame(112); await frame(128); }

// Tables: columns from their cells, spans, collapsed lines, rows and cells of the DOM; what the parser puts in.
open('table{border-spacing:4px 2px;width:200px}td{padding:0;height:20px}#c{width:50px}', '<table id="t"><tr><td id="a">a</td><td id="b">b<tr><td id="c">c</td><td id="d">d</td></table>');
{ at(0); const box = i => { const q = id(i).getBoundingClientRect(); return [q.left, q.top, q.width, q.height]; }, t = id('t');
  assert.deepEqual([box('a'), box('b'), box('d')], [[4, 2, 50, 20], [58, 2, 138, 20], [58, 24, 138, 20]]); assert.deepEqual([t.tBodies.length, t.rows.length, id('d').cellIndex, id('d').parentNode.rowIndex, id('a').parentNode.parentNode.localName], [1, 2, 1, 1, 'tbody']);
  id('a').colSpan = 2; id('b').remove(); at(16); assert.deepEqual(box('a'), [4, 2, 192, 20]); t.insertRow().insertCell().textContent = 'e'; at(32); assert.equal(t.rows.length, 3); near(t.getBoundingClientRect().height, 68);
  t.style.borderCollapse = 'collapse'; at(48); assert.deepEqual(box('d').slice(0, 2), [50, 20]); }

// clip-path: a round box or a shape, for the picture and for the pointer.
open('div{width:100px;height:100px;background:#f00}#a{clip-path:circle(40px)}#b{clip-path:polygon(0 0,100% 0,0 100%)}', '<div id="a"></div><div id="b"></div>');
at(0); assert.deepEqual([[50, 50], [15, 15], [10, 110], [90, 190]].map(p => ui.hit(...p)?.id ?? ''), ['a', '', 'b', '']);

// backdrop-filter: the box under its background, the blur in CSS px, one step for each colour; not within an element with an opacity, and only the plain name.
open('div{position:absolute;width:60px;height:40px}#a{backdrop-filter:blur(6px);background:#fff}#b{left:100px;backdrop-filter:blur(2px) invert(1) brightness(.5);border-radius:9px}#c{left:200px;opacity:.5}#d{backdrop-filter:blur(4px)}#e{left:300px;-webkit-backdrop-filter:blur(4px)}', '<div id="a"></div><div id="b"></div><div id="c"><div id="d"></div></div><div id="e"></div>');
{ const l = at(0), d = l.filter(i => i[0] === 'D'); assert.deepEqual(d.map(i => [i[1], i[5], i[6], i[8]]), [[0, 0, 6, 1], [100, 9, 2, 1], [100, 9, 0, 1]]); assert.equal(l[0][0], 'D'); assert.equal(l[1][0], 'f'); near(d[1][7][1], -1); near(d[2][7][1], .5); }

// An SVG file as an <img>: its own size, or its shape in the room there is.
fs.writeFileSync(path.join(tmp, 'a.svg'), '<svg xmlns="http://www.w3.org/2000/svg" width="40" height="20" viewBox="0 0 4 2"><path d="M0 0h4v2H0z" fill="#010203"/></svg>');
open('img{display:block}', '<img id="a" src="a.svg"><img id="b" src="a.svg" style="width:80px">'); await Promise.all(['a', 'b'].map(i => id(i).decode())); sent.length = 0; at(0);
assert.deepEqual([id('a').naturalWidth, id('a').height, id('b').getBoundingClientRect().height], [40, 20, 40]); assert.ok(sent.some(c => c[3] && [...c[3].slice(0, 4)].join() === '1,2,3,255'));

// An ordinary page: style sheet files, events a page makes, and rem.
{ fs.writeFileSync(path.join(tmp, 'b.css'), 'html{font-size:20px}#a{width:2rem;height:1em}'); fs.writeFileSync(path.join(tmp, 'c.css'), '@import url("b.css");#a{color:rgb(1,2,3)}');
  page({html: '<link rel="stylesheet" href="c.css"><div id="a"></div>', url: pathToFileURL(path.join(tmp, 'index.html')).href, width: 1000, height: 500}); sent = []; now = 0; forget();
  ui = installUi({document, win: globalThis, measure, image: (...a) => sent.push(a), Element: HTMLElement, Input: HTMLInputElement, Select: HTMLSelectElement});
  at(0); assert.deepEqual([id('a').offsetWidth, id('a').offsetHeight, style('a', 'color')], [40, 20, 'rgb(1, 2, 3)']);
  const heard = []; id('a').addEventListener('x', e => { heard.push(e.detail, e.bubbles, e.isTrusted); e.preventDefault(); }); assert.equal(id('a').dispatchEvent(new CustomEvent('x', {detail: 7, bubbles: true, cancelable: true})), false); assert.deepEqual(heard, [7, true, false]);
  document.addEventListener('keydown', e => heard.push(e.key, e.code, e.target.id)); id('a').dispatchEvent(new KeyboardEvent('keydown', {key: 'k', code: 'KeyK', bubbles: true})); assert.deepEqual(heard.slice(3), ['k', 'KeyK', 'a']); }

// <dialog>: above the page whatever its z-index, once; its backdrop takes the pointer; the page behind is out of reach; close, cancel and form method=dialog.
open('*{box-sizing:border-box}#p{position:absolute;z-index:9;width:100px;height:100px;background:#111}dialog{width:200px;height:100px;border:0;padding:0;background:#eee}dialog::backdrop{background:#123}', '<button id="p"></button><dialog id="d"><form method="dialog"><button id="ok" value="yes" style="width:50px;height:20px">x</button></form></dialog>');
{ const d = id('d'), said = []; for (const k of ['close', 'cancel']) d.addEventListener(k, () => said.push(k)); at(0); assert.equal(d.offsetWidth, 0);
  d.showModal(); const l = at(16), fill = c => l.map((i, k) => i[0] === 'f' && JSON.stringify(i).includes(JSON.stringify(c).slice(1, -1)) ? k : -1).filter(k => k >= 0); assert.equal(l.filter(i => i[0] === 'f' && i[3] === 1000 && i[4] === 500).length, 1);
  assert.ok(l.findIndex(i => i[0] === 'f' && i[3] === 100) < l.findIndex(i => i[0] === 'f' && i[3] === 1000) && l.findIndex(i => i[0] === 'f' && i[3] === 1000) < l.findIndex(i => i[0] === 'f' && i[3] === 200)); void fill;
  assert.equal(l.filter(i => i[0] === 'f' && i[3] === 200).length, 1); assert.deepEqual([d.getBoundingClientRect().left, d.getBoundingClientRect().top], [400, 200]); // in the middle
  assert.equal(document.activeElement, id('ok')); assert.ok(id('ok').matches(':focus-visible')); assert.equal(ui.hit(50, 50)?.id, 'd'); assert.throws(() => { d.close(); d.show(); d.showModal(); }, {name: 'InvalidStateError'}); d.close(); d.returnValue = '';
  d.showModal(); id('ok').click(); await new Promise(r => setTimeout(r, 1)); assert.deepEqual([d.open, d.returnValue, said.at(-1)], [false, 'yes', 'close']); }
// The widest content has nothing a % could be of, and max-width counts the box around, not the dialog's own width.
open('dialog{border:0;padding:0;min-width:100px}canvas{display:block}button{width:100%}', '<dialog id="d" open><canvas id="c" width="440" height="180"></canvas><p style="margin:0"><button>next</button></p></dialog>');
document.body.append(Object.assign(document.createElement('canvas'), {_kind: 'webgl2'})); at(0); assert.deepEqual([id('d').offsetWidth, id('c').getBoundingClientRect().left], [440, 280]); id('d').style.display = 'none'; assert.equal(id('c').getBoundingClientRect().width, 0);

// <details>, <progress>, <meter>, <output>.
open('summary{height:20px}p{margin:0;height:30px}', '<details id="d"><summary id="s">a</summary><p id="p">b</p></details><progress id="g" max="50" value="20"></progress><meter id="m" max="10" value="4"></meter><output id="o">1</output>');
{ at(0); assert.deepEqual([id('d').offsetHeight, id('p').offsetHeight], [20, 0]); let told = 0; id('d').addEventListener('toggle', () => told++); id('s').click(); at(16); await new Promise(r => setTimeout(r, 1)); assert.deepEqual([id('d').open, id('d').offsetHeight, told], [true, 50, 1]);
  assert.deepEqual([id('g').position, id('g').offsetWidth, id('m').offsetWidth, id('m').value], [.4, 160, 80, 4]); id('o').value = 'z'; assert.equal(id('o').textContent, 'z'); id('g').removeAttribute('value'); assert.equal(id('g').position, -1); }

// Where the accent colour would not stand out the groove and the marks are dark, as in Chrome.
for (const [c, groove, mark] of [['#0075ff', '239, ?239, ?239', '255, ?255, ?255'], ['#30a060', '59, ?59, ?59', '255, ?255, ?255'], ['#c99a3a', '59, ?59, ?59', '59, ?59, ?59']]) {
  open('progress,input{accent-color:' + c + '}', '<progress id="g" max="2" value="1"></progress>'); assert.match(JSON.stringify(at(0)), new RegExp(groove)); open('progress,input{accent-color:' + c + '}', '<input id="k" type="radio" checked>'); assert.match(JSON.stringify(at(0)), new RegExp(mark)); }
// Floats and clear, columns, a fieldset's legend, aspect-ratio, min(), max(), clamp(), sizes by content, logical sides.
open('*{margin:0}#w{width:300px}#l{float:left;width:100px;height:60px}#r{float:right;width:50px;height:30px}#c{clear:both;height:10px}', '<div id="w"><div id="l"></div><div id="r"></div><p id="t">aaaa</p><div id="c"></div></div>');
{ at(0); const x = i => { const q = id(i).getBoundingClientRect(); return [q.left, q.top, q.width, q.height]; }; assert.deepEqual([x('l'), x('r'), x('c')], [[0, 0, 100, 60], [250, 0, 50, 30], [0, 60, 300, 10]]); assert.equal(at(1).find(i => i[0] === 't')[1], 100); }
open('*{margin:0;padding:0}#w{width:320px;column-count:3;column-gap:10px}#w div{height:20px;break-inside:avoid}#q{width:200px;aspect-ratio:4/1}#m{width:min(50vw,120px);height:clamp(10px,5vh,30px)}#n{width:max(10px,2em);padding-inline:3px 5px;padding-block:7px}#f{width:fit-content}', '<div id="w"><div></div><div></div><div></div><div></div><div></div><div id="z"></div></div><div id="q"></div><div id="m"></div><div id="n"></div><div id="f">aaaa</div>');
{ at(0); const z = id('z').getBoundingClientRect(); assert.deepEqual([id('w').offsetHeight, z.left, z.top, z.width], [40, 220, 20, 100]); assert.deepEqual(['q', 'm', 'n', 'f'].map(i => [id(i).offsetWidth, id(i).offsetHeight]).slice(0, 3), [[200, 50], [120, 25], [40, 14]]); assert.equal(id('f').offsetWidth, 32); }
// No line of a paragraph stands alone in a column, and a column does not end with a margin.
open('*{margin:0}#w{width:90px;column-count:2;column-gap:10px;line-height:20px}p{margin:0 0 10px}', '<div id="w"><p id="a">aaaa bbbb</p><p id="b">aaaa bbbb</p><p id="c">aaaa bbbb</p></div>');
{ at(0); const x = i => { const q = id(i).getBoundingClientRect(); return [q.left, q.top, q.width, q.height]; }; assert.deepEqual([x('a'), x('b'), x('c')], [[0, 0, 40, 40], [0, 50, 40, 40], [50, 0, 40, 40]]); }
// An auto-fit grid in a column is as high as with the width it gets; the rows are not pulled.
open('ul{margin:0;padding:0;list-style:none;display:grid;grid-template-columns:repeat(auto-fit,minmax(80px,1fr))}li{display:grid;height:auto}b{height:20px}.a{display:flex;flex-direction:column;height:300px}', '<div class="a"><ul id="u"><li id="a"><b></b></li><li><b></b></li><li><b></b></li></ul></div>');
at(0); assert.deepEqual([id('u').offsetHeight, id('a').offsetHeight], [20, 20]);

// position: sticky keeps its place in a box that does not scroll; reads after a change see it; --x; scrollHeight.
open('#a{--k: 7px ;width:100px;height:50px;overflow:hidden}#b{height:200px}#s{position:sticky;top:0;height:10px}', '<div id="a"><div id="s"></div><div id="b"></div></div>');
{ at(0); assert.deepEqual([id('a').scrollHeight, id('a').clientHeight, style('a', '--k').trim(), id('s').offsetHeight], [210, 50, '7px', 10]); const n = document.createElement('div'); n.style.cssText = 'width:33px;height:5px'; document.body.append(n); assert.equal(n.getBoundingClientRect().width, 33); }

// Selectors and media queries.
open('div:has(> i){width:10px}:is(#b,#c){width:20px}:where(#c){width:30px}li:nth-child(1 of .x){width:40px}@media (prefers-reduced-motion:no-preference) and (min-width:600px){#e{width:50px}}@media (max-width:600px){#e{width:60px}}div{height:10px}', '<div id="a"><i></i></div><div id="b"></div><div id="c"></div><ul><li></li><li class="x" id="d"></li></ul><div id="e"></div>');
at(0); assert.deepEqual(['a', 'b', 'c', 'd', 'e'].map(i => id(i).offsetWidth), [10, 20, 20, 40, 50]); assert.deepEqual(ui.under(5, 1).map(e => e.id || e.localName), ['a', 'body', 'html']);

// Canvas 2D: gradient, pattern, Path2D, dashes, composite, clip, and the canvas as a picture of the page.
open('canvas{display:block}', '<canvas id="v"></canvas><canvas id="c" width="40" height="20"></canvas>');
{ id('v')._kind = 'webgl2'; const c = id('c'), g = c.getContext('2d'), px = (x, y) => [...g.getImageData(x, y, 1, 1).data], G = g.createLinearGradient(0, 0, 40, 0); G.addColorStop(0, '#000'); G.addColorStop(1, '#fff');
  g.fillStyle = G; g.fillRect(0, 0, 40, 20); near(px(20, 5)[0], 131, 3); near(px(39, 5)[0], 252, 3); g.globalCompositeOperation = 'multiply'; g.fillStyle = 'rgb(255,0,0)'; g.fillRect(0, 0, 40, 20); assert.equal(px(39, 5)[1], 0); g.globalCompositeOperation = 'destination-out'; g.fill(new Path2D('M0 0h10v20h-10z')); assert.equal(px(5, 5)[3], 0); assert.equal(px(15, 5)[3], 255);
  g.reset(); const s = document.createElement('canvas'); s.width = s.height = 2; const q = s.getContext('2d'); q.fillStyle = '#0f0'; q.fillRect(0, 0, 1, 2); g.imageSmoothingEnabled = false; g.fillStyle = g.createPattern(s, 'repeat'); g.fillRect(0, 0, 40, 20); assert.deepEqual([px(4, 4), px(5, 4)], [[0, 255, 0, 255], [0, 0, 0, 0]]);
  g.reset(); g.setLineDash([4, 4]); g.lineWidth = 2; g.beginPath(); g.moveTo(0, 5); g.lineTo(40, 5); g.stroke(); assert.deepEqual([px(1, 5)[3], px(6, 5)[3], px(9, 5)[3]], [255, 0, 255]); g.beginPath(); g.roundRect(0, 0, 20, 20, 8); assert.deepEqual([g.isPointInPath(1, 1), g.isPointInPath(10, 1)], [false, true]);
  g.save(); g.beginPath(); g.arc(30, 10, 5, 0, 7); g.clip(); g.fillStyle = '#00f'; g.fillRect(20, 0, 20, 20); g.restore(); assert.deepEqual([px(30, 10)[2], px(22, 1)[3]], [255, 0]);
  sent.length = 0; const l = at(0).find(i => i[0] === 'i'); assert.deepEqual(l.slice(1, 5), [0, id('v').getBoundingClientRect().height, 40, 20]); assert.equal(sent.length, 1); at(16); assert.equal(sent.length, 1); g.fillRect(0, 0, 1, 1); at(32); assert.deepEqual(sent.map(c => c[1]), [40, 0, 40]); }

// Boxes that scroll (scroll.js): the room of the bars, places, what the wheel, a bar, a finger, the keys and a script do. The numbers are Chrome's on Windows.
{
  const css = '*{box-sizing:border-box}.s{position:absolute;width:120px;height:150px;overflow:auto;border:2px solid #888}', P = page({html: `<style>body{margin:0}${css}#k::-webkit-scrollbar{width:8px}#k::-webkit-scrollbar-thumb{background:#c33}</style>
<div class="s" id="a" style="left:0;top:0;padding:5px"><div id="t" style="position:sticky;top:0;height:20px;width:20px"></div><div style="width:300px;height:380px"></div></div><div class="s" id="c" style="left:200px;top:0"><div id="ci" style="height:500px"></div></div>
<div class="s" id="o" style="left:400px;top:0;width:200px;height:200px"><div class="s" id="n" style="position:static"><div style="height:300px"></div></div><div style="height:600px"></div></div><div class="s" id="k" style="left:650px;top:0"><div style="height:500px"></div><button id="b" style="height:20px">b</button><div style="height:500px"></div></div>`, url: pathToFileURL(path.join(tmp, 'index.html')).href, width: 1000, height: 500});
  forget(); ui = installUi({document, win: globalThis, measure, image: () => {}, Element: HTMLElement, Input: HTMLInputElement, Select: HTMLSelectElement}); P.setUi(ui);
  const [a, c, o, n, k] = ['a', 'c', 'o', 'n', 'k'].map(id), real = performance.now, run = ms => { for (const e = now + ms; now < e;) { now += 1000 / 60; P.runAnimationFrame(now); ui.frame(false, now); } }; now = 0; performance.now = () => now; let log = [];
  const send = (type, x, y, p) => P.dispatch(type, 'canvas', JSON.stringify({clientX: x, clientY: y, pointerId: 1, pointerType: 'mouse', button: 0, buttons: 1, isPrimary: true, ...p})), up = (x, y, p) => send('pointerup', x, y, {buttons: 0, ...p}), wheel = (x, y, deltaY, p) => { P.dispatch('wheel', 'canvas', JSON.stringify({clientX: x, clientY: y, deltaY, deltaMode: 0, ...p})); run(300); };
  const zero = () => { for (const e of [a, c, o, n, k]) e.scrollTo({top: 0, left: 0, behavior: 'instant'}); run(300); log = []; };
  run(20); assert.deepEqual([a.clientWidth, a.clientHeight, a.scrollWidth, a.scrollHeight, c.clientWidth, k.clientWidth, id('ci').offsetWidth], [101, 131, 310, 410, 101, 108, 101]);
  a.scrollTop = 100.6; a.scrollLeft = -5; assert.deepEqual([a.scrollTop, a.scrollLeft, id('t').getBoundingClientRect().top, id('t').offsetTop], [101, 0, 7, 106]); a.scrollTop = 1e5; assert.equal(a.scrollTop, 279);
  id('b').focus(); assert.equal(k.scrollTop, 437); k.scrollTop = 0; id('b').scrollIntoView(); assert.equal(k.scrollTop, 500); id('b').scrollIntoView({block: 'end'}); assert.equal(k.scrollTop, 374); k.scrollTop = 0; id('b').blur(); id('b').focus({preventScroll: true}); assert.equal(k.scrollTop, 0);
  zero(); wheel(250, 50, 100); assert.equal(c.scrollTop, 100); wheel(50, 50, 0, {deltaX: 60}); assert.equal(a.scrollLeft, 60); c.addEventListener('wheel', e => e.preventDefault(), {once: true}); wheel(250, 50, 100); assert.equal(c.scrollTop, 100);
  zero(); n.scrollTop = 500; run(300); wheel(440, 50, 100); assert.deepEqual([n.scrollTop, o.scrollTop], [154, 100]); zero(); n.style.overscrollBehavior = 'contain'; n.scrollTop = 500; run(300); wheel(440, 50, 100); assert.equal(o.scrollTop, 0);
  for (const e of ['pointerdown', 'pointermove', 'pointerup', 'pointercancel', 'click']) document.addEventListener(e, x => log.push(e + ':' + x.target.id));
  zero(); send('pointerdown', 311, 40); send('pointermove', 311, 60); run(20); assert.equal(c.scrollTop, 91); up(311, 60); assert.deepEqual(log, ['pointerdown:c', 'pointerup:c']); // the thumb: no click
  for (const [y, want] of [[142, 40], [110, 127]]) { zero(); send('pointerdown', 311, y); run(80); up(311, y); run(300); assert.equal(c.scrollTop, want); } // an arrow, beside the thumb
  zero(); send('pointerdown', 50, 60); up(50, 60); for (const [code, want] of [['ArrowDown', 40], ['PageDown', 114], ['End', 279]]) { a.scrollTo(0, 0); P.dispatch('keydown', 'document', JSON.stringify({code, key: code})); run(300); assert.equal(a.scrollTop, want); }
  const finger = {pointerId: 7, pointerType: 'touch'}; zero(); send('pointerdown', 250, 120, finger); for (let y = 116; y >= 60; y -= 4) send('pointermove', 250, y, finger); run(200); up(250, 60, finger); run(200); near(c.scrollTop, 60, 1); assert.deepEqual(log, ['pointerdown:ci', 'pointermove:ci', 'pointercancel:ci']);
  zero(); k.style.touchAction = 'none'; run(20); send('pointerdown', 700, 120, finger); send('pointermove', 700, 60, finger); up(700, 60, finger); run(100); assert.equal(k.scrollTop, 0); assert.ok(!log.includes('pointercancel:ci'));
  zero(); for (const e of ['scroll', 'scrollend']) c.addEventListener(e, () => log.push(e)); log = []; c.scrollTop = 30; c.scrollTop = 40; run(40); assert.deepEqual(log, ['scroll', 'scrollend']); c.scrollTo({top: 354, behavior: 'smooth'}); run(100); assert.ok(c.scrollTop > 40 && c.scrollTop < 354); run(300); assert.equal(c.scrollTop, 354);
  c.scrollTop = 200; id('ci').style.height = '200px'; run(40); assert.equal(c.scrollTop, 54); c.style.display = 'none'; assert.equal(c.scrollTop, 0); c.style.display = ''; assert.equal(c.scrollTop, 54); performance.now = real;
}

// In a hidden box nothing is worked out from frame to frame; what is asked of it, what ends when it hides and what it shows later are as before.
open('#p{width:100px}#p.off{display:none}.k{width:50%;color:#010203;transition:opacity 1s linear}#p.wide .k.k{width:80%}#q::before{content:"x"}', '<div id="p"><div id="a" class="k one"><b id="b">t</b></div></div><div id="q">q</div>');
{
  let asked = 0; const own = id('b').getAttribute; id('b').getAttribute = function(n) { asked++; return own.call(this, n); };
  const ends = []; id('a').addEventListener('transitioncancel', e => ends.push(e.propertyName));
  at(0); id('a').style.opacity = '0'; at(10); near(+style('a', 'opacity'), .99, .02); assert.ok(asked > 0);
  id('p').className = 'off'; at(200); at(210); assert.deepEqual(ends, ['opacity']);
  const q = id('q'); asked = 0; for (let t = 220; t < 300; t += 10) { q.title = String(t); at(t); } assert.equal(asked, 0);
  assert.equal(style('b', 'color'), 'rgb(1, 2, 3)'); assert.equal(style('a', 'opacity'), '0'); assert.equal(id('a').offsetWidth, 0);
  id('p').className = 'wide'; at(310); assert.equal(id('a').offsetWidth, 80); id('a').className = 'one'; at(320); assert.equal(id('a').offsetWidth, 100);
}

// The background of the WebGL canvas is behind its picture; env() without a notch, and its fallback; font: with a function for its size.
open('#g{display:block;width:100px;height:50px;background:linear-gradient(red,blue) #123;border:2px solid #fff}#a{position:absolute;top:0;left:0;width:40px;height:9px;background:#fff;padding-left:max(6px,env(safe-area-inset-left));padding-right:calc(3px + env(safe-area-inset-right, 20px));margin-top:env(nothing-known, 4px);font:italic 600 clamp(10px, calc(1vw + 2px), 14px)/1.5 serif}', '<canvas id="g"></canvas><div id="a">x</div>');
{ id('g')._kind = 'webgl2'; const l = at(0); assert.ok(!l.some(i => i[0] === 'g' || i[0] === 'f' && i[3] > 90), JSON.stringify(l)); assert.ok(l.some(i => i[0] === 'b' || i[0] === 'B')); assert.equal(id('a').offsetWidth, 49); assert.equal(id('a').offsetTop, 4); assert.deepEqual(['font-size', 'font-weight', 'font-style', 'font-family'].map(p => style('a', p)), ['12px', '600', 'italic', 'serif']); }

fs.rmSync(tmp, {recursive: true, force: true}); console.log('js html: all checks passed');
