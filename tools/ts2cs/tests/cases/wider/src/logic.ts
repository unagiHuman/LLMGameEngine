// Ordinary TypeScript that used to stop: the same text must come out of node and of the C#.
interface Options { a: number; b?: number; name?: string }
interface Shape { kind: string; area(scale: number): number }

function grow(): string {
  const xs: number[] = [];
  for (let i = 0; i < 5; i++) xs.push(i * i);
  xs.push(100, 200);
  const last = xs.pop(), first = xs.shift();
  xs.unshift(-1);
  const removed = xs.splice(1, 2, 7, 8, 9);
  const ys = [...xs, ...removed, 0.5];
  const alias = xs;
  alias.length = 3;
  const doubled = xs.map(x => x * 2);
  const zeros = new Array<number>(4).fill(0);
  zeros[2] = 3;
  const typed = new Float32Array(ys), ints = new Uint8Array([1, 300, -1]);
  const half = ints[0] / 2;
  return `${last} ${first} ${xs.join()} ${ys.length} ${doubled.join('/')} ${zeros.join()} ${typed.length} ${ints[1]} ${ints[2]} ${half} ${Math.max(...ys)}`;
}
function spread(): string {
  const base: Options = {a: 1, b: 2}, over: Options = {a: 5};
  const merged: Options = {...base, ...over, name: 'm'};
  const flags: Record<string, number> = {ONE: 1, TWO: 2};
  const more: Record<string, number> = {...flags, TWO: 3, THREE: 4};
  delete more.ONE;
  return `${merged.a} ${merged.b} ${merged.name} ${Object.keys(more).join()} ${more['TWO']} ${Object.values(flags).length}`;
}
function truth(flag?: boolean, n?: number, s?: string): string {
  const parts: string[] = [];
  if (flag) parts.push('flag'); else parts.push('no-flag');
  if (n) parts.push('n' + n);
  if (!s) parts.push('empty');
  parts.push(s || 'default', String(n ?? -1));
  if (flag && n) parts.push('both');
  return parts.join('|');
}
function flow(limit: number): string {
  let out = '', hits = 0;
  outer: for (let y = 0; y < 5; y++) {
    for (let x = 0; x < 5; x++) {
      if (x === y) continue outer;
      if (x * y > limit) break outer;
      hits++;
    }
  }
  for (const k of ['a', 'b', 'c', 'd']) switch (k) {
    case 'a': { out += 'A'; break; }
    case 'b': out += 'B';
    case 'c': out += 'C'; break;
    default: out += '?';
  }
  return out + hits;
}
function collections(): string {
  const seen = new Set([3, 1, 3]), names = new Map<string, number>([['x', 1], ['y', 2]]);
  let text = '';
  for (const [k, v] of names) text += k + v;
  for (const v of names.values()) text += v;
  const missing = names.get('z');
  const list = Array.from({length: 3}, (_, i) => i * 10), copy = Array.from(seen);
  const [p, q = 9, r = 8] = [1, 2].map(x => x + 1);
  return `${text} ${seen.size} ${missing === undefined} ${list.join()} ${copy.length} ${p}${q}${r} ${Math.max(1, 5, 2, 4)} ${Math.min(...[3, 2, 6])}`;
}
class Counter {
  private n = 0;
  constructor(readonly step: number, private readonly label: string) {}
  get value(): number { return this.n; }
  set value(v: number) { this.n = v * this.step; }
  get text(): string { return this.label + this.n; }
}
function objects(): string {
  const c = new Counter(3, 'c');
  c.value = 4;
  const square: Shape = {kind: 'square', area(scale: number) { return scale * scale; }};
  const {a, b = 7}: Options = {a: 1};
  const once = (() => { const k = 2; return k * 21; })();
  const cache: Record<string, number> = {};
  cache['k'] ??= once;
  return `${c.value} ${c.text} ${square.kind}${square.area(3)} ${a}${b} ${once} ${cache.k}`;
}
const pick = (s: string): number => Number(s || 4);
function text(): string {
  return 'a-b-c'.replace(/-/g, '+') + 'x.y'.replace('.', ',') + '7'.padStart(3, '0') + 'one two'.split(' ').length + pick('');
}
export function report(): string {
  return [grow(), spread(), truth(), truth(true, 2, 'hi'), truth(false, 0, ''), flow(3), collections(), objects(), text()].join('\n');
}
