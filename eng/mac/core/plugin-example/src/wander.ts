// A small push for every fish, always the same for the same seed. The C version beside it does the same steps.
export function push(v: Float32Array, seed: number): number {
  let s = seed;
  for (let i = 0; i < v.length; i++) { s = (s * 16807) % 2147483647; v[i] += (s / 2147483647 - 0.5) * 0.02; }
  return s;
}
