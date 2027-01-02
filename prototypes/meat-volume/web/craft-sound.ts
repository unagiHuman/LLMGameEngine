// The small sounds of handwork, made from filtered noise and played beside the mixed sound of the game.
class CraftSound {
  private noise?: AudioBuffer;
  private hiss?: { gain: GainNode; filter: BiquadFilterNode };
  constructor(private readonly context: () => AudioContext | undefined) {}

  private ready() {
    const c = this.context();
    if (!c || c.state !== 'running') return;
    if (!this.noise) {
      this.noise = c.createBuffer(1, c.sampleRate, c.sampleRate);
      const d = this.noise.getChannelData(0);
      for (let n = 0; n < d.length; n++) d[n] = Math.random() * 2 - 1;
    }
    return c;
  }

  /** A lasting rub, breath or crackle: how loud, and how bright in Hz. */
  rub(loud: number, tone: number) {
    const c = this.ready();
    if (!c) return;
    if (!this.hiss) {
      if (loud <= 0) return;
      const source = c.createBufferSource(), filter = c.createBiquadFilter(), gain = c.createGain();
      source.buffer = this.noise!; source.loop = true; filter.type = 'bandpass'; filter.Q.value = .8; gain.gain.value = 0;
      source.connect(filter).connect(gain).connect(c.destination); source.start();
      this.hiss = { gain, filter };
    }
    this.hiss.gain.gain.setTargetAtTime(Math.min(.35, loud), c.currentTime, .04);
    if (loud > 0) this.hiss.filter.frequency.setTargetAtTime(tone, c.currentTime, .05);
  }

  /** A short knock or snap. */
  knock(tone: number, long = .07, loud = .5) {
    const c = this.ready();
    if (!c) return;
    const source = c.createBufferSource(), filter = c.createBiquadFilter(), gain = c.createGain(), at = c.currentTime;
    source.buffer = this.noise!; filter.type = 'bandpass'; filter.frequency.value = tone; filter.Q.value = 4;
    gain.gain.setValueAtTime(loud, at); gain.gain.exponentialRampToValueAtTime(.001, at + long);
    source.connect(filter).connect(gain).connect(c.destination);
    source.start(at, Math.random() * .8, long + .02);
  }
}
