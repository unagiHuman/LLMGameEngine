// Classic worker so the Emscripten factory and the page use the same bundles.
'use strict';

let game;
self.onmessage = async ({data}) => {
  if (data.flush) { if (game?.store.FS) game.store.look(); return; }
  const {id, value, ahead} = data;
  try {
    if (ahead || id === 0) {
      importScripts('browser.js', 'store.js', 'Meat.js');
      const api = await import('./simulation.js');
      game = new SimulationWorker(new MeatStore(text => game.note(text)), api);
    }
    if (ahead) { const pieces = await game.help(ahead, createMeat); self.postMessage({pieces}, pieces.map(([, bytes]) => bytes.buffer)); return; }
    const reply = id === 0 ? await game.boot(value, createMeat) : game.step(id, value);
    self.postMessage({id, value: reply.value}, reply.transfer);
  } catch (e) {
    self.postMessage({id, error: e.stack || String(e)});
  }
};
