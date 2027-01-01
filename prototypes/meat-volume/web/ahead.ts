// The start of a game, shared among a few workers. Each helper is the game's
// own program, which makes one share of the deer and the sounds (Ahead.cs)
// and ends. The game takes the pieces over, and makes itself whatever lacks.
type AheadPiece = [name: string, bytes: Uint8Array<ArrayBuffer>];
type AheadRequest = { module: WebAssembly.Module; options: number; share: number };

class AheadPieces {
  private readonly pieces: Map<string, Uint8Array<ArrayBuffer>>;
  constructor(pieces: AheadPiece[] = [], readonly share = 0) { this.pieces = new Map(pieces); }
  give(what: number, number: number, bytes: Uint8Array<ArrayBuffer>) { this.pieces.set(what + ':' + number, bytes); }
  find(what: number, number: number, last: boolean) {
    const name = what + ':' + number, some = this.pieces.get(name);
    if (last) this.pieces.delete(name);
    return some;
  }
  all(): AheadPiece[] { return [...this.pieces]; }
}

// One processor stays free for the page and one for the system. A phone
// gains nothing from more than its fast cores.
function aheadHelpers(processors = navigator.hardwareConcurrency || 2) {
  return Math.max(0, Math.min(4, processors - 2));
}

async function workAhead(module: WebAssembly.Module, options: number, many = aheadHelpers(), patience = 30000) {
  const shares = Array.from({length: many}, (_, n) => new Promise<AheadPiece[]>(done => {
    let worker: Worker | undefined, clock = 0;
    const end = (pieces: AheadPiece[], trouble?: unknown) => {
      clearTimeout(clock);
      worker?.terminate();
      if (trouble) console.warn('A helper of the start failed, the game makes its share', trouble);
      done(pieces);
    };
    try {
      worker = new Worker('worker.js', {name: 'wild-cooking-ahead-' + n});
      clock = setTimeout(() => end([], 'too slow'), patience);
      worker.onmessage = ({data}) => end(data.pieces ?? [], data.error);
      worker.onerror = e => { e.preventDefault(); end([], e.message || 'no worker'); };
      worker.postMessage({ahead: {module, options, share: (many << 8) | (n + 1)} satisfies AheadRequest});
    } catch (e) { end([], e); }
  }));
  return (await Promise.all(shares)).flat();
}
