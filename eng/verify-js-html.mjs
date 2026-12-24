// node eng/verify-js-html.mjs   (no GPU, no .NET)
// The page's visible HTML (js/engine/ui.js): CSS transitions, shadows and <img> boxes, against values worked out from CSS.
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

// Images: 200 x 100 pixels.
open('img{display:block}', '<img id="a" src="a.png"><img id="b" src="a.png" width="50"><img id="c" src="a.png" style="width:100px;height:100px;object-fit:cover"><img id="d" src="a.png" style="max-height:20px"><div style="display:flex;height:40px"><img id="e" src="a.png"></div>');
at(0); await new Promise(r => { let n = 5; for (const i of 'abcde') id(i).addEventListener('load', () => --n || r()); });
const box = i => { const r = id(i).getBoundingClientRect(); return [r.width, r.height]; }, drawn = at(20);
assert.deepEqual(['a', 'b', 'c', 'd', 'e'].map(box), [[200, 100], [50, 25], [100, 100], [40, 20], [80, 40]]);
assert.deepEqual(drawn[2][6], [50, 0, 100, 100]); assert.equal(sent.length, 5); at(40); assert.equal(sent.length, 5);
id('a').remove(); at(60); assert.deepEqual(sent.at(-1), [1, 0, 0, null]);
fs.rmSync(tmp, {recursive: true, force: true}); console.log('js html: all checks passed');
