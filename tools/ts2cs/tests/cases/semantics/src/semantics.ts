// Forms whose C# must calculate what JavaScript calculates. tests/behaviour.mjs runs both and compares the lines.
export interface Base { id: number; at?: number }
export interface Leaf extends Base { name: string }
export interface Spot { x: number; tag?: string }
export interface Save { score: number; name: string; sound: boolean; best?: number; last: number | null; steps: number[]; spots: Spot[]; keys: Record<string, number>; grid: number[][]; home: Spot; mode: 'a' | 'b' }
class Counter { total = 0; add(a: number, b: number): number { this.total += a * b; return this.total; } }
const load = (text: string): Save => JSON.parse(text);
const log = (name: string, v: number) => { console.log(name + ' ' + v); };
const flag = (name: string, v: boolean) => { console.log(name + ' ' + (v ? 'yes' : 'no')); };
function end(start: number, cap?: number): number { return cap !== undefined ? start + cap : -1; }
function label(b: Base): number { return b.at !== undefined ? b.at * 2 : b.id; }

export function run(): void {
  // Elements of typed arrays: always double arithmetic, one conversion at the write.
  const f = new Float32Array(4), u = new Uint32Array(3), b = new Uint8Array(4), h = new Uint16Array(2);
  f[0] = 0.1; f[1] = 0.7; f[2] = 16777216; f[3] = 1.5;
  log('sub', f[1] - f[0]); log('mul', f[0] * f[1]); log('neg', -f[0] - f[1]); log('nest', (f[1] - f[0]) * (f[1] - f[0]));
  log('int-float', 3 * f[0]); log('length', f.length * f[1]); log('pick', (f[0] > 1 ? f[0] : f[1]) * f[0]);
  u[0] = 1; u[1] = 2; u[2] = 4294967295;
  log('uint', u[0] - u[1]); log('uint-add', u[2] + u[2]); log('uint-div', u[0] / u[1]);
  f[2] += 1.5; f[3] *= 0.1; f[1] /= 3; f[0] -= 0.05;
  let step = 0; const next = () => step++; f[next()] += 0.1; f[step++] *= f[0]; u[--step] |= 8; for (let i = 0; i < 2; i++) f[next()] -= 0.3;
  log('once', step); log('once', u[1]); u[1] = 2;
  for (let i = 0; i < 4; i++) log('compound', f[i]);
  b[0] = 200; b[0] *= 0.5; b[1] = 10; b[1] += 0.9; b[1] += 0.9; b[2] = 250; b[2] += 10; b[3] = 5; b[3] -= 7;
  for (let i = 0; i < 4; i++) log('byte', b[i]);
  h[0] = 65535; h[0] += 3; h[1] = 7; h[1] /= 2; log('short', h[0]); log('short', h[1]);
  // ToInt32 and number to text.
  for (const x of [0, -0, 5, -5, 2147483648, 4294967297, -4294967297, 1e15, 1e20, 1.9, -1.9, NaN, Infinity]) { log('int32', x | 0); log('uint32', x >>> 0); }
  log('imul', Math.imul(1103515245, 123456789));
  for (const x of [0, -0, 12, -12, 2147483647, 2147483648, 0.1, 123456.75, 1e20, 1.5e20, -1e20, 123456789012345680000, 1e21, -2.5e21, 0.000001, 0.0000123, -0.00001, 1e-7, 2.5e-10, NaN, Infinity]) console.log('text ' + x);
  log('log1p', Math.log1p(0)); log('log1p', Math.log1p(1)); log('expm1', Math.expm1(0));
  for (const x of [0, 1e308, NaN, -Infinity, f[0] / 0]) { flag('finite', Number.isFinite(x)); flag('nan', Number.isNaN(x)); }
  // Missing map keys, optional numbers.
  const ages = new Map<string, number>(); ages.set('a', 0);
  const none = ages.get('b'), zero = ages.get('a');
  flag('missing', none === undefined); flag('zero', zero === undefined);
  let k = ages.get('c'); if (k === undefined) { k = 7; ages.set('c', k); } log('filled', k + 1); log('again', ages.get('c')!); log('or', ages.get('d') ?? 4);
  log('cap', end(1)); log('cap', end(1, 0)); log('at', label({ id: 3 })); log('at', label({ id: 3, at: 5 }));
  // Interfaces that extend an interface.
  const leaves: Leaf[] = [{ id: 1, name: 'x' }, { id: 2, name: 'y', at: 4 }, { id: 3, name: 'z' }, { id: 4, name: 'w' }];
  for (const l of leaves) log(l.name, label(l));
  // Array methods.
  const cut = leaves.splice(1, 2); log('cut', cut.length); log('left', leaves.length); leaves.splice(-1, 0, cut[0]); for (const l of leaves) console.log('order ' + l.name);
  log('filter', leaves.filter((_, i) => i !== 0).length); log('index', leaves.findIndex(l => l.name === 'w')); flag('some', leaves.some((l, i) => l.id === i));
  const slots: (Leaf | null)[] = leaves.map(() => null); slots[1] = cut[1]; flag('slot', slots[0] === null); flag('slot', slots[1] === null);
  f.fill(2); f.fill(0.1, 1, -1); b.fill(300); b.fill(-1, 2); for (let i = 0; i < 4; i++) { log('fill', f[i]); log('fill', b[i]); }
  // Whole numbers, character codes, flags of a regular expression.
  for (const x of [0, -0, 3, 3.5, -7, 1e300, 9007199254740992, NaN, Infinity]) { flag('integer', Number.isInteger(x)); flag('safe', Number.isSafeInteger(x)); }
  console.log(String.fromCharCode(72, 105, 65536 + 33) + String.fromCharCode(12354));
  for (const key of ['KeyW', 'keyq', 'w', 'Key', 'KeyR']) flag('key', /^(Key)?[WASDQE]$/i.test(key));
  // copyWithin, set, fill and reduce.
  const w = new Float32Array([1, 2, 3, 4, 5, 6]), line = (name: string, a: Float32Array) => { let s = name; for (let i = 0; i < a.length; i++) s += ' ' + a[i]; console.log(s); };
  w.copyWithin(0, 2); line('within', w); w.copyWithin(1, 0, 3); line('within', w); w.copyWithin(-2, -6, -3); line('within', w); w.copyWithin(4, 0); line('within', w); w.copyWithin(0, 5, 2); line('within', w);
  const small = new Int8Array(4).fill(-1); small.fill(200); log('sbyte', small[2]); const lod = new Uint8Array(4); lod.set(b, 0); log('set', lod[1]);
  log('reduce', leaves.reduce((p, l) => p.id > l.id ? p : l).id); log('reduce', [4, 9, 2].reduce((p, x) => p - x));
  // A bound method keeps its object.
  let counter = new Counter(); const first = counter, add = counter.add.bind(counter); counter = new Counter(); add(2, 3); add(4, 5); log('bind', first.total); log('bind', counter.total);
  // undefined && condition kept as a value: undefined, false and true.
  for (const at of [undefined, 1, 9]) {
    const leaf: Leaf | undefined = at === undefined ? undefined : { id: at, name: 'q' };
    const near = leaf && leaf.id < 5; const both = near && at === 1;
    flag('near', near === undefined); flag('near', near === false); flag('near', near === true); flag('both', both === undefined); if (near) console.log('is near'); flag('both', !both);
  }
  // Weak map and Object.assign.
  const weak = new WeakMap<Leaf, Counter>(); weak.set(leaves[0], first); flag('weak', weak.has(leaves[0])); flag('weak', weak.get(leaves[1]) === undefined); log('weak', weak.get(leaves[0])!.total); flag('weak', weak.delete(leaves[0])); flag('weak', weak.has(leaves[0]));
  const target = { a: 1, b: 2, c: 'x' }; Object.assign(target, { a: 5, c: 'y' }); console.log(target.c + target.a + target.b);
  // JSON.parse into declared types.
  const save = load('{"score":1.5e3,"name":"A\\u3042\\n\\"","sound":true,"last":null,"steps":[1,-0.25,1e-7],"spots":[{"x":3},{"x":4,"tag":"t"}],"keys":{"b":1,"a":2,"b":3},"grid":[[1],[2,3],[]],"home":{"x":7,"extra":1},"mode":"b","score":12}');
  log('score', save.score); console.log(save.name); flag('sound', save.sound); flag('best', save.best === undefined); flag('last', save.last === null); log('steps', save.steps[2]); log('steps', save.steps.length);
  for (const p of save.spots) console.log(p.x + ' ' + (p.tag ?? 'none')); log('keys', save.keys.b); log('keys', Object.keys(save.keys).length); log('grid', save.grid[1][1]); log('home', save.home.x); console.log(save.mode);
  const list = JSON.parse('[true,false]') as boolean[]; flag('list', list[0]); const n = JSON.parse(' -12.5 ') as number; log('number', n);
}
