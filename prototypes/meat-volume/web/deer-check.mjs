// node deer-check.mjs <browser.js> <deer.bin>: the deer made in TypeScript against the one of the native version.
// deer.bin: dotnet MeatVolume.dll deer-dump deer.bin
import fs from 'node:fs';
import vm from 'node:vm';

const [script, reference] = process.argv.slice(2), file = fs.readFileSync(reference), want = new Map();
for (let at = 0; at < file.length;) {
  const length = file.readInt32LE(at), name = file.toString('latin1', at += 4, at += length), count = file.readInt32LE(at);
  at += 4;
  want.set(name, Float32Array.from({ length: count }, (_, n) => file.readFloatLE(at + n * 4)));
  at += count * 4;
}
// Only the deer: the rest of the bundle needs a page.
const source = fs.readFileSync(script, 'utf8'), from = source.indexOf('var DeerPart;'), to = source.indexOf('\nclass WorkshopGuides');
if (from < 0 || to < from) throw Error('The deer is not in this bundle');
const { deer, DeerView, DeerLeg, DeerPart } = vm.runInThisContext(`(() => {${source.slice(from, to)}\nreturn { deer, DeerView, DeerLeg, DeerPart }; })()`);

let bad = 0;
const compare = (name, have, allowed, known = want.get(name)) => {
  let worst = 0, where = -1, over = 0;
  for (let n = 0; n < known.length; n++) {
    const off = Math.abs(known[n] - have[n]);
    if (!(off <= allowed)) over++;
    if (!(off <= worst)) { worst = off; where = n; }
  }
  const ok = known.length === have.length && over === 0;
  if (!ok) bad++;
  console.log(`${ok ? 'ok  ' : 'FAIL'} ${name}: ${known.length}/${have.length}, farthest ${worst.toExponential(1)} at ${where}, over ${over}`);
};
const pick = (v, step, from, to) => Float32Array.from({ length: v.length / step * (to - from) }, (_, n) => v[Math.trunc(n / (to - from)) * step + from + n % (to - from)]);
const mesh = (name, { vertices, colors, indices }) => {
  const v = want.get(name + ':v');
  compare(name + ' faces', indices, 0, want.get(name + ':i'));
  compare(name + ' places', pick(vertices, 8, 0, 3), 5e-6, pick(v, 8, 0, 3));
  compare(name + ' normals', pick(vertices, 8, 3, 6), .03, pick(v, 8, 3, 6));
  compare(name + ' gloss', pick(vertices, 8, 6, 8), 1e-3, pick(v, 8, 6, 8));
  compare(name + ' colours', colors, 4e-3, want.get(name + ':c'));
};
const view = new DeerView(), foot = [...want.get('foot')], begin = performance.now();
view.prepare();
console.log(`made in ${(performance.now() - begin).toFixed(0)} ms`);
const names = { Body: 'body', Tail: 'legs', Loop: 'loop', LoopFar: 'loop-far', TailCoat: 'leg-coat', TailCoatFar: 'far-legs', Head: 'head', Horn: 'horn', Eye: 'eye', HornFar: 'horn-far', EyeFar: 'eye-far', Ear: 'ear', EarFar: 'ear-far' };
for (const [part, name] of Object.entries(names)) mesh('hunt-deer-' + name, view.build(new Float32Array([DeerView.tag, ...foot, DeerPart[part]])));
const states = { whole: [0, 1, 1, 0, 0, -1, 0], going: [.37, 1, 1, 1, 0, -1, 0], slit: [.1, .45, .45, 1, 0, -1, 0], low: [.45, .7, .45, 1, 1, 8, 3], falls: [.45, 1, .45, 1, 1, 21, -3], bare: [1, 1, 1, 1, 0, -1, 0] };
for (let n = 0; n < 4; n++) for (const [name, state] of Object.entries(states))
  mesh(`leg-${n}-${name}`, view.build(new Float32Array([DeerView.tag, ...foot, DeerPart.Leg + n, ...state, 0, 0, 0])));
const { outline, hide } = deer;
for (const [name, values] of [['trunk', outline.trunk], ['thigh', outline.thigh], ['shoulder', outline.shoulder], ['legbones', outline.legBones], ['shoulderbones', outline.shoulderBones], ['anchors', outline.anchors]]) compare(name, values, 1e-6);
compare('along', [0, 1, 2, 3].flatMap(n => { const l = new DeerLeg(n); return Array.from({ length: 24 }, (_, s) => [...l.core(s / 20), ...l.arm(s * .13 % 1, s / 20)]).flat(); }), 2e-5);
const places = want.get('hide'), made = new Float32Array(places.length);
for (let n = 0; n < places.length; n += 6) {
  const [x, y, z] = places.subarray(n, n + 3), [tone, pale] = hide.summer(x, y, z);
  made.set([x, y, z, tone, pale, hide.nap(x, y, z)], n);
}
compare('hide', made, 2e-3);
console.log(bad ? `${bad} differ` : 'the same deer');
process.exitCode = bad ? 1 : 0;
