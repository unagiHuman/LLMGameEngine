// Plays the game's mixed sound. It may only begin with a tap, and it runs only while pictures are made: hidden, stopped or lost pages are silent.
'use strict';
class MeatSounds {
  constructor() { this.sent = this.at = this.when = this.starved = 0; this.want = 2400; this.last = 0; setInterval(() => { if (performance.now() - this.last > 400) this.sleep(); }, 250); document.addEventListener('visibilitychange', () => { if (document.hidden) this.sleep(); }); }
  // Called by every tap and key: the first one opens the sound, a later one brings it back after a phone call.
  wake() {
    const Context = window.AudioContext ?? window.webkitAudioContext; if (!Context || navigator.userActivation?.hasBeenActive === false) return; // a finger that has only come down does not count yet
    if (!this.context) try { this.context = new Context({ latencyHint: 'interactive', sampleRate: 48000 }); this.open(); } catch (e) { console.warn('no sound: ' + e); }
    if (!this.asleep) this.resume();
  }
  async open() {
    const c = this.context;
    try {
      await c.audioWorklet.addModule('ring.js'); const node = new AudioWorkletNode(c, 'meat', { numberOfInputs: 0, outputChannelCount: [2] });
      node.port.onmessage = e => this.told(...e.data); this.send = pcm => node.port.postMessage(pcm, [pcm.buffer]); this.node = node;
    } catch (e) { // a page without https has no audio thread
      console.log('sound without an audio thread: ' + e); const ring = new Ring(c.sampleRate), node = this.node = c.createScriptProcessor(1024, 0, 2); this.want = 4800;
      node.onaudioprocess = o => { ring.pull(o.outputBuffer.getChannelData(0), o.outputBuffer.getChannelData(1)); this.told(ring.at, c.currentTime, ring.starved); }; this.send = pcm => ring.push(pcm);
    }
    this.node.connect(c.destination);
  }
  // A picture that came too late empties the ring; from then on a little more is kept in it.
  told(at, when, starved) { this.at = at; this.when = when; if (starved > this.starved && this.steady) this.want = Math.min(7200, this.want + 800); this.starved = starved; }
  resume() { const c = this.context; if (c && c.state !== 'running' && c.state !== 'closed') c.resume().catch(() => {}); }
  sleep() { if (this.context?.state === 'running') this.context.suspend().catch(() => {}); this.asleep = true; this.steady = false; }
  // After every picture: the mixer goes on in step with time, heard or not.
  demand() {
    const now = performance.now(), gone = Math.min(100, now - this.last); this.last = now; if (this.asleep && !document.hidden) { this.asleep = false; this.resume(); }
    if (!this.send || this.context.state !== 'running') return -Math.max(1, Math.round(gone * 48));
    const waiting = this.sent - this.at - Math.max(0, this.context.currentTime - this.when) * 48000, need = Math.min(8192, Math.round(this.want - waiting)); return need < 128 ? 0 : need;
  }
  play(pcm) {
    if (!this.send || this.asleep || this.context.state !== 'running') return;
    this.sent += pcm.length / 2; this.send(pcm); this.steady = true;
  }
  picture(hear) {
    const need = this.demand();
    if (need < 0) hear(-need);
    if (need > 0) this.play(hear(need));
  }
}
