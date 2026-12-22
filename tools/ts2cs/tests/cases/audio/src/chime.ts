/** Short tones on a context of its own or a shared one, as a game without three.js sounds writes them. */
export class Chime {
  finished = 0;
  private readonly ctx: AudioContext;
  private readonly out: GainNode;
  private last: OscillatorNode | null = null;

  constructor(shared: AudioContext | null) {
    this.ctx = shared ?? new AudioContext();
    this.out = this.ctx.createGain();
    this.out.gain.value = 0.2;
    this.out.connect(this.ctx.destination);
  }

  ring(step: number): void {
    const { ctx } = this;
    if (ctx.state === 'suspended') ctx.resume().catch(() => {});
    const tone = ctx.createOscillator(), envelope = ctx.createGain(), at = ctx.currentTime + 0.01;
    tone.frequency.setValueAtTime(440 + step * 10, at);
    tone.frequency.exponentialRampToValueAtTime(880, at + 0.1);
    envelope.gain.setValueAtTime(0, at);
    envelope.gain.linearRampToValueAtTime(1, at + 0.02);
    envelope.gain.linearRampToValueAtTime(0, at + 0.12);
    tone.connect(envelope).connect(this.out);
    tone.onended = () => { this.finished++; };
    tone.addEventListener('ended', () => tone.disconnect());
    tone.start(at);
    tone.stop(at + 0.15);
    this.last = tone;
  }
}
