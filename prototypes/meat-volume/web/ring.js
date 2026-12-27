// The samples waiting to be heard: 48 kHz stereo of 16 bits goes in, what the sound card asks for comes out. Loaded by the page and by its audio thread.
'use strict';
class Ring {
  constructor(rate) { this.size = 32768; this.pcm = new Int16Array(this.size * 2); this.step = 48000 / rate; this.wrote = this.at = this.starved = 0; this.level = 0; this.open = false; }
  push(pcm) { for (let n = 0; n < pcm.length; n += 2) { const i = this.wrote++ % this.size * 2; this.pcm[i] = pcm[n]; this.pcm[i + 1] = pcm[n + 1]; } if (this.wrote - this.at > this.size) this.at = this.wrote - this.size; }
  // Without samples it fades out within 3 ms instead of clicking, and begins again when 20 ms are there.
  pull(left, right) {
    for (let n = 0; n < left.length; n++) {
      const have = this.wrote - this.at; if (this.open && have < 160) { this.open = false; this.starved++; } else if (!this.open && have > 960) this.open = true;
      this.level = Math.max(0, Math.min(1, this.level + (this.open ? .008 : -.008))); if (have < 2 || !this.level && !this.open) { left[n] = right[n] = 0; continue; }
      const whole = Math.floor(this.at), part = this.at - whole, a = whole % this.size * 2, b = (whole + 1) % this.size * 2, l = this.level / 32768;
      left[n] = (this.pcm[a] + (this.pcm[b] - this.pcm[a]) * part) * l; right[n] = (this.pcm[a + 1] + (this.pcm[b + 1] - this.pcm[a + 1]) * part) * l; this.at += this.step;
    }
  }
}
if (globalThis.registerProcessor) registerProcessor('meat', class extends AudioWorkletProcessor {
  constructor() { super(); this.ring = new Ring(sampleRate); this.turn = 0; this.port.onmessage = e => this.ring.push(e.data); }
  process(_, outputs) { const o = outputs[0]; this.ring.pull(o[0], o[1] ?? o[0]); if (++this.turn % 8 === 0) this.port.postMessage([this.ring.at, currentTime, this.ring.starved]); return true; }
});
