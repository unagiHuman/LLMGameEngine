// Run by verify-js-bridge.mjs. After an offline context's sound its params still say their last values.
const c = new OfflineAudioContext(1, 4800, 48000), g = c.createGain(), o = c.createConstantSource();
g.gain.setValueAtTime(0.25, 0); g.gain.linearRampToValueAtTime(0.75, 0.05); o.connect(g).connect(c.destination); o.start();
try {
  await c.startRendering();
  if (g.gain.value !== 0.75 || o.offset.value !== 1 || c.listener.positionX.value !== 0) throw Error('gain ' + g.gain.value);
  console.log('PASS offline values');
} catch (e) { console.error('FAIL offline values ' + e); }
