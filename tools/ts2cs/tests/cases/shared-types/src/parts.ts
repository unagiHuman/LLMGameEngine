// An object literal without a type name that holds this module's own class, used here and in index.ts.
export class Layer { gain = 1; }
export function mixer() { const low = new Layer(), all = [low]; return { low, all }; }
export const gain = (m: ReturnType<typeof mixer>): number => m.low.gain + m.all.length;
