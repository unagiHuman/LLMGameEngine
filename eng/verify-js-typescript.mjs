// The TypeScript of the pages (tools/typescript): enum and its kind give running code on the same lines, and wrong types are found.
//   node eng/verify-js-typescript.mjs
import assert from 'node:assert/strict';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import {pathToFileURL} from 'node:url';
import {createRequire, stripTypeScriptTypes} from 'node:module';
import {erasable} from '../tools/typescript/erasable.mjs';
import {checkTypes} from '../tools/typescript/check.mjs';

const ts = createRequire(import.meta.url)('../third_party/typescript-5.7.3/typescript.js');
const dir = fs.mkdtempSync(path.join(os.tmpdir(), 'js-typescript-')), src = path.join(dir, 'src'); fs.mkdirSync(src);
try {
  const source = `export enum Kind { Rock = 3, Tree, // a comment
  Name = 'x' }
export const enum Two { A, B = A + 5 }
namespace Inner {
  export const y = \`a
b\`;
  export function f(n: number): number { return n * 2; }
}
enum Kind2 { A } enum Kind2 { B = 1 }
declare enum Gone { A }
class Base { constructor(readonly z: number) {} }
export class P extends Base {
  w = 1;
  constructor(public x: number, private y?: string) { super(x + 1)
    this.w = 2; }
}
export class Q { constructor(private readonly a = 5,
  protected b = a + 1) { this.b++; } get sum() { return this.a + this.b; } }
export default class { constructor(public v = 1) {} }
export const line = new Error('x').stack!.split('\\n')[1];
export const all = [Kind.Tree, Kind[3], Kind.Name, Two.B, Inner.y, Inner.f(4), new P(7).z, new P(7).x, new P(8).w, Kind2[0], Kind2[1], new Q().sum];
`;
  const code = erasable(ts, 'rules.ts', source);
  assert.equal(code.split('\n').length, source.split('\n').length);
  const file = path.join(dir, 'rules.mjs'); fs.writeFileSync(file, stripTypeScriptTypes(code));
  const m = await import(pathToFileURL(file));
  assert.deepEqual(m.all, [4, 'Rock', 'x', 5, 'a\nb', 8, 8, 7, 2, 'A', 'B', 12]);
  assert.equal(new m.default().v, 1);
  assert.match(m.line, /:20:\d+/);
  const plain = `type A = {x: number};\nexport const f = (a: A): number => a.x as number;\n`;
  assert.equal(erasable(ts, 'plain.ts', plain), plain);

  const put = (name, text) => fs.writeFileSync(path.join(dir, name), text);
  put('src/rules.ts', source); put('src/part.js', 'export const loose = 1;'); put('src/swarm.compute.ts', 'this is not checked');
  put('src/index.ts', `import * as THREE from 'three';
import {OrbitControls} from 'three/addons/controls/OrbitControls.js';
import {Kind} from './rules.ts';
import {loose} from './part.js';
import {anything} from '../js/engine/ecs.js';
const camera: THREE.PerspectiveCamera = new THREE.PerspectiveCamera(50); new OrbitControls(camera, document.body);
export const k: Kind = Kind.Rock, n: number = loose + anything;
`);
  assert.deepEqual(checkTypes(ts, dir), []);
  put('src/bad.ts', `import * as THREE from 'three';\nexport const n: number = new THREE.Vector3().nothing;\nexport let s: string = 5;\n`);
  assert.deepEqual(checkTypes(ts, dir).map(e => e.match(/^(\S+) JS_TYPE (TS\d+)/).slice(1).join(' ')), ['src/bad.ts:2:46 TS2339', 'src/bad.ts:3:12 TS2322']);
  fs.rmSync(path.join(src, 'bad.ts'));
  put('src/loose.ts', 'export const f = a => a;\n'); assert.equal(checkTypes(ts, dir).length, 1);
  put('tsconfig.json', '{"compilerOptions": {"strict": false}}'); assert.deepEqual(checkTypes(ts, dir), []);
  assert.deepEqual(fs.readdirSync(dir).sort(), ['rules.mjs', 'src', 'tsconfig.json']);
  console.log('JS_TYPESCRIPT PASS');
} finally { fs.rmSync(dir, {recursive: true}); }
