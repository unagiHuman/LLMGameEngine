// The start of a game, shared among a few workers. Each helper is the game's
// own program, which makes one share of the deer and the sounds (Ahead.cs)
// and ends. The game takes the pieces over, and makes itself whatever lacks.
type AheadPiece = [name: string, bytes: Uint8Array<ArrayBuffer>];
type AheadRequest = { module: WebAssembly.Module; options: number; share: number; keep?: string };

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

// What the helpers made, kept for the next visit. It hangs on nothing but the
// program, whose mark (see build.sh) names it; another program clears it away.
// Without it, or when a share lacks, the helpers work as on the first visit.
class AheadStore {
  static readonly table = 'shares';
  private constructor(private readonly base: IDBDatabase) {}
  static open(patience = 2000) {
    return new Promise<AheadStore>((done, fail) => {
      const clock = setTimeout(() => fail(Error('no answer')), patience);
      const r = indexedDB.open('wild-cooking-ahead', 1);
      r.onupgradeneeded = () => r.result.createObjectStore(AheadStore.table);
      r.onsuccess = () => { clearTimeout(clock); r.result.onversionchange = () => r.result.close(); done(new AheadStore(r.result)); };
      r.onerror = () => { clearTimeout(clock); fail(r.error); };
    });
  }
  private ended(t: IDBTransaction) {
    return new Promise<void>((done, fail) => { t.oncomplete = () => done(); t.onabort = t.onerror = () => fail(t.error); });
  }
  /** One share. Its bytes are copied before this returns, so they may be handed over at once. */
  put(program: string, share: number, pieces: AheadPiece[]) {
    const t = this.base.transaction(AheadStore.table, 'readwrite'), all = t.objectStore(AheadStore.table), end = this.ended(t);
    all.delete(IDBKeyRange.upperBound([program], true));
    all.delete(IDBKeyRange.lowerBound([program, []], true));
    all.put(pieces, [program, share >> 8, share & 255]);
    return end;
  }
  async all(program: string): Promise<AheadPiece[] | undefined> {
    const t = this.base.transaction(AheadStore.table), all = t.objectStore(AheadStore.table), end = this.ended(t);
    const found = await new Promise<AheadPiece[][] | undefined>((done, fail) => {
      const keys = all.getAllKeys(IDBKeyRange.bound([program], [program, []]));
      keys.onerror = () => fail(keys.error);
      keys.onsuccess = () => {
        const whole = (keys.result as [string, number, number][]).map(k => k[1]).find((many, _, some) => some.filter(m => m === many).length === many);
        if (!whole) { done(undefined); return; }
        const shares = all.getAll(IDBKeyRange.bound([program, whole], [program, whole, []]));
        shares.onerror = () => fail(shares.error);
        shares.onsuccess = () => done(shares.result);
      };
    });
    await end;
    return found?.flat();
  }
  close() { this.base.close(); }
}

/** The pieces kept by an earlier visit, if all are there. */
async function keptAhead(program: string) {
  let store: AheadStore | undefined;
  try { store = await AheadStore.open(); return await store.all(program); }
  catch (e) { console.warn('What was made at the last visit cannot be read', e); return undefined; }
  finally { store?.close(); }
}

// One processor stays free for the page and one for the system. A phone
// gains nothing from more than its fast cores, and has no memory for more.
function aheadHelpers(processors = navigator.hardwareConcurrency || 2, memory = (navigator as { deviceMemory?: number }).deviceMemory ?? 4) {
  return Math.max(0, Math.min(processors >= 12 && memory >= 8 ? 8 : 4, processors - 2));
}

async function workAhead(module: WebAssembly.Module, options: number, many = aheadHelpers(), keep?: string, patience = 30000) {
  const shares = Array.from({length: many}, (_, n) => new Promise<AheadPiece[]>(done => {
    let worker: Worker | undefined, clock = 0;
    const end = (pieces: AheadPiece[], trouble?: unknown) => {
      clearTimeout(clock);
      if (trouble || !keep) worker?.terminate();
      else clock = setTimeout(() => worker?.terminate(), patience); // it still keeps its share for the next visit
      if (trouble) console.warn('A helper of the start failed, the game makes its share', trouble);
      done(pieces);
    };
    try {
      worker = new Worker('worker.js', {name: 'wild-cooking-ahead-' + n});
      clock = setTimeout(() => end([], 'too slow'), patience);
      worker.onmessage = ({data}) => {
        if (data.kept) { clearTimeout(clock); worker?.terminate(); } else end(data.pieces ?? [], data.error);
      };
      worker.onerror = e => { e.preventDefault(); end([], e.message || 'no worker'); };
      worker.postMessage({ahead: {module, options, share: (many << 8) | (n + 1), keep} satisfies AheadRequest});
    } catch (e) { end([], e); }
  }));
  return (await Promise.all(shares)).flat();
}
