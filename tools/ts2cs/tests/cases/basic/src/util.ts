// Number semantics and small helpers.
export const { sin, cos, max, hypot, PI } = Math;
export type Vec = [number, number, number];
export interface Probe { at: Vec; weight: number; label: string }

let state = 12345;
export function next(lo = 0, hi = 1): number {
  state = (Math.imul(1103515245, state) + 12345) >>> 0;
  return lo + (hi - lo) * (state / 4294967296);
}
export const half = (n: number) => (n | 0) / 2;
export const safe = (x: number) => 1 / (x || 1);
export const wrap = (x: number, m: number) => ((x % m) + m) % m;
export const scale = (v: Vec, s: number): Vec => [v[0] * s, v[1] * s, v[2] * s];
export const table = new Float32Array(16);
for (let i = 0; i < table.length; i++) table[i] = next();

export class Counter {
  count = 0;
  items: Probe[] = [];
  start: number;
  constructor(start: number) { this.start = start; this.count = start; }
  add(p: Probe): number { this.items.push(p); return ++this.count; }
}
