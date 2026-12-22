// Engine.Js.Game (J22): Web Audio on the engine. The names and behaviour are the browser's (AudioContext,
// OfflineAudioContext, GainNode, AudioBufferSourceNode, OscillatorNode, PannerNode, AnalyserNode, BiquadFilterNode,
// AudioBuffer, AudioParam, AudioListener); the graph renders in C# (Engine.Rendering/AudioGraph/WebAudioGraph.cs) on an audio thread into
// WASAPI, 128 frames at a time, apart from the page's frames. This file only keeps the page's view of the nodes and
// posts what the page does (__audio.post). Other nodes and methods stop with JS_AUDIO_UNSUPPORTED_<name>.
// Differences from a browser: spec/js-backend-browser-surface-v1.md (Web Audio).

const OP = {create: 0, connect: 1, disconnect: 2, param: 3, attr: 4, start: 5, stop: 6, release: 7};
const KIND = {gain: 1, source: 2, oscillator: 3, panner: 4, analyser: 5, biquad: 6};
const EV = {set: 0, linear: 1, exponential: 2, target: 3, cancel: 4, hold: 5, now: 6};
const FLT = 3.4028234663852886e38;

export function installAudio(win, A) {
  const unsupported = (name, what) => { throw Object.assign(Error(`JS_AUDIO_UNSUPPORTED_${name}: ${what ?? name} is not in the Engine.Js Web Audio surface`), {name: 'NotSupportedError'}); };
  const finite = (v, what) => { if (typeof v !== 'number' || !Number.isFinite(v)) throw new TypeError(`${what}: the value is not a finite number`); return v; };
  const domError = (message, name) => new DOMException(message, name);
  const contexts = new Set();
  const released = new FinalizationRegistry(({ctx, id}) => { if (ctx._state !== 'closed') A.post(ctx._id, OP.release, id, 0, 0, 0, 0, 0, 0); });

  class AudioParam {
    #ctx; #node; #index; #def; #min; #max; #rate; #v; #vt = -1;
    constructor(ctx, node, index, def, min, max, rate) { this.#ctx = ctx; this.#node = node; this.#index = index; this.#def = def; this.#min = min; this.#max = max; this.#rate = rate; }
    get defaultValue() { return this.#def; }
    get minValue() { return this.#min; }
    get maxValue() { return this.#max; }
    get automationRate() { return this.#rate; }
    set automationRate(v) { if (v !== this.#rate) unsupported('automationRate', `automationRate '${v}' for this param`); }
    // The value of the last rendered quantum; just after a set, the value set (as Chrome).
    get value() {
      const t = A.time(this.#ctx._id);
      if (t === this.#vt) return this.#v;
      const v = A.param(this.#ctx._id, this.#node, this.#index);
      return Number.isNaN(v) ? this.#def : v;
    }
    set value(v) {
      finite(v, 'AudioParam.value');
      this.#v = Math.fround(Math.min(Math.max(v, this.#min), this.#max)); this.#vt = A.time(this.#ctx._id);
      this.#post(EV.now, this.#vt, v);
    }
    #post(ev, x, y, z = 0, w = 0) { this._post(ev, x, y, z, w); }
    _post(ev, x, y, z, w) { A.post(this.#ctx._id, OP.param, this.#node, this.#index, ev, x, y, z, w); }
    _target() { return [this.#node, this.#index]; }
    #time(t, what) { finite(t, what); if (t < 0) throw new RangeError(`${what}: the time is negative`); return t; }
    setValueAtTime(v, t) { finite(v, 'setValueAtTime'); this.#post(EV.set, this.#time(t, 'setValueAtTime'), v); return this; }
    linearRampToValueAtTime(v, t) { finite(v, 'linearRampToValueAtTime'); this.#post(EV.linear, this.#time(t, 'linearRampToValueAtTime'), v, this.#ctx.currentTime, this.value); return this; }
    exponentialRampToValueAtTime(v, t) {
      finite(v, 'exponentialRampToValueAtTime');
      if (v === 0) throw new RangeError('exponentialRampToValueAtTime: the value is 0');
      this.#post(EV.exponential, this.#time(t, 'exponentialRampToValueAtTime'), v, this.#ctx.currentTime, this.value); return this;
    }
    setTargetAtTime(v, t, tau) {
      finite(v, 'setTargetAtTime'); finite(tau, 'setTargetAtTime');
      if (tau < 0) throw new RangeError('setTargetAtTime: the time constant is negative');
      this.#post(EV.target, this.#time(t, 'setTargetAtTime'), v, tau); return this;
    }
    setValueCurveAtTime() { unsupported('setValueCurveAtTime', 'AudioParam.setValueCurveAtTime'); }
    cancelScheduledValues(t) { this.#post(EV.cancel, this.#time(t, 'cancelScheduledValues'), 0); return this; }
    cancelAndHoldAtTime(t) { this.#post(EV.hold, this.#time(t, 'cancelAndHoldAtTime'), 0); return this; }
  }

  const MODES = ['max', 'clamped-max', 'explicit'], INTERP = ['speakers', 'discrete'];
  class AudioNode extends EventTarget {
    #ctx; #count; #mode; #interp; #ins; #outs;
    constructor(ctx, kind, ins, outs, count = 2, mode = 'max', interp = 'speakers', id) {
      super();
      if (!(ctx instanceof BaseAudioContext)) throw new TypeError('the first argument is not a BaseAudioContext');
      this.#ctx = ctx; this.#ins = ins; this.#outs = outs; this.#count = count; this.#mode = mode; this.#interp = interp;
      this._id = id ?? ctx._nextId++;
      if (kind) { A.post(ctx._id, OP.create, this._id, kind, 0, 0, 0, 0, 0); released.register(this, {ctx, id: this._id}); }
    }
    get context() { return this.#ctx; }
    get numberOfInputs() { return this.#ins; }
    get numberOfOutputs() { return this.#outs; }
    get channelCount() { return this.#count; }
    set channelCount(v) {
      if (!(v >= 1 && v <= 32)) throw domError(`channelCount ${v} is out of range`, 'NotSupportedError');
      if (v > 2) unsupported('channelCount', `channelCount ${v} (the engine mixes 1 or 2 channels)`);
      this.#count = v; this._attr(100, v);
    }
    get channelCountMode() { return this.#mode; }
    set channelCountMode(v) { if (!MODES.includes(v)) return; this.#mode = v; this._attr(101, MODES.indexOf(v)); }
    get channelInterpretation() { return this.#interp; }
    set channelInterpretation(v) { if (!INTERP.includes(v)) return; this.#interp = v; this._attr(102, INTERP.indexOf(v)); }
    _attr(code, v) { A.post(this.#ctx._id, OP.attr, this._id, code, 0, v, 0, 0, 0); }
    _param(index, def, min = -FLT, max = FLT, rate = 'a-rate') { return new AudioParam(this.#ctx, this._id, index, def, min, max, rate); }
    connect(dest, output = 0, input = 0) {
      if (output >= this.#outs) throw domError(`output ${output} is out of range`, 'IndexSizeError');
      if (dest instanceof AudioParam) {
        const [node, index] = dest._target();
        if (node < 0) unsupported('connect', 'connecting to an AudioListener param');
        A.post(this.#ctx._id, OP.connect, this._id, node, index, 0, 0, 0, 0);
        return undefined;
      }
      if (!(dest instanceof AudioNode)) throw new TypeError('connect: the destination is not an AudioNode or AudioParam');
      if (dest.context !== this.#ctx) throw domError('connect: the destination is in another context', 'InvalidAccessError');
      if (input >= dest.numberOfInputs) throw domError(`input ${input} is out of range`, 'IndexSizeError');
      A.post(this.#ctx._id, OP.connect, this._id, dest._id, -1, 0, 0, 0, 0);
      return dest;
    }
    disconnect(dest) {
      if (dest === undefined || typeof dest === 'number') A.post(this.#ctx._id, OP.disconnect, this._id, -1, -2, 0, 0, 0, 0);
      else if (dest instanceof AudioParam) { const [node, index] = dest._target(); A.post(this.#ctx._id, OP.disconnect, this._id, node, index, 0, 0, 0, 0); }
      else A.post(this.#ctx._id, OP.disconnect, this._id, dest._id, -1, 0, 0, 0, 0);
    }
  }
  const handler = (proto, name) => {
    const key = Symbol(name);
    Object.defineProperty(proto, 'on' + name, {configurable: true, enumerable: true,
      get() { return this[key] ?? null; },
      set(f) { if (this[key]) this.removeEventListener(name, this[key]); this[key] = typeof f === 'function' ? f : null; if (this[key]) this.addEventListener(name, this[key]); }});
  };

  class AudioDestinationNode extends AudioNode {
    constructor(ctx, channels) { super(ctx, 0, 1, 0, channels, 'explicit', 'speakers', 0); this._max = channels; }
    get maxChannelCount() { return this._max; }
  }
  class AudioListener {
    #ctx; #p;
    constructor(ctx) {
      this.#ctx = ctx;
      const d = [0, 0, 0, 0, 0, -1, 0, 1, 0];
      this.#p = d.map((v, i) => new AudioParam(ctx, -1, i, v, -FLT, FLT, 'a-rate'));
    }
    get positionX() { return this.#p[0]; } get positionY() { return this.#p[1]; } get positionZ() { return this.#p[2]; }
    get forwardX() { return this.#p[3]; } get forwardY() { return this.#p[4]; } get forwardZ() { return this.#p[5]; }
    get upX() { return this.#p[6]; } get upY() { return this.#p[7]; } get upZ() { return this.#p[8]; }
    setPosition(x, y, z) { [x, y, z].forEach((v, i) => { this.#p[i].value = v; }); }
    setOrientation(x, y, z, ux, uy, uz) { [x, y, z, ux, uy, uz].forEach((v, i) => { this.#p[3 + i].value = v; }); }
  }

  class GainNode extends AudioNode {
    #gain;
    constructor(ctx, o = {}) { super(ctx, KIND.gain, 1, 1); this.#gain = this._param(0, 1); init(this, o, ['gain']); }
    get gain() { return this.#gain; }
  }

  class AudioScheduledSourceNode extends AudioNode {
    _started = false;
    start(when = 0, offset, duration) {
      if (this._started) throw domError('start: the node was already started', 'InvalidStateError');
      finite(when, 'start'); if (when < 0) throw new RangeError('start: the time is negative');
      this._started = true; this.context._playing.add(this);
      A.post(this.context._id, OP.start, this._id, 0, 0, when, offset ?? 0, duration ?? -1, 0);
    }
    stop(when = 0) {
      if (!this._started) throw domError('stop: the node was not started', 'InvalidStateError');
      finite(when, 'stop'); if (when < 0) throw new RangeError('stop: the time is negative');
      A.post(this.context._id, OP.stop, this._id, 0, 0, when, 0, 0, 0);
    }
  }
  handler(AudioScheduledSourceNode.prototype, 'ended');

  class AudioBufferSourceNode extends AudioScheduledSourceNode {
    #buffer = null; #rate; #detune; #loop = false; #ls = 0; #le = 0;
    constructor(ctx, o = {}) {
      super(ctx, KIND.source, 0, 1);
      this.#rate = this._param(0, 1, -FLT, FLT, 'k-rate'); this.#detune = this._param(1, 0, -FLT, FLT, 'k-rate');
      init(this, o, ['buffer', 'loop', 'loopStart', 'loopEnd', 'playbackRate', 'detune']);
    }
    get buffer() { return this.#buffer; }
    set buffer(b) {
      if (b !== null && !(b instanceof AudioBuffer)) throw new TypeError('buffer: not an AudioBuffer');
      if (b && this.#buffer) throw domError('buffer: a buffer was already set', 'InvalidStateError');
      this.#buffer = b;
      A.buffer(this.context._id, this._id, b ? b._channels() : null, b ? b.sampleRate : 0);
    }
    get playbackRate() { return this.#rate; }
    get detune() { return this.#detune; }
    get loop() { return this.#loop; }
    set loop(v) { this.#loop = !!v; this._attr(1, this.#loop ? 1 : 0); }
    get loopStart() { return this.#ls; }
    set loopStart(v) { this.#ls = finite(v, 'loopStart'); this._attr(2, v); }
    get loopEnd() { return this.#le; }
    set loopEnd(v) { this.#le = finite(v, 'loopEnd'); this._attr(3, v); }
    start(when = 0, offset, duration) {
      if (offset !== undefined && (finite(offset, 'start') < 0)) throw new RangeError('start: the offset is negative');
      if (duration !== undefined && (finite(duration, 'start') < 0)) throw new RangeError('start: the duration is negative');
      super.start(when, offset, duration);
    }
  }

  const WAVES = ['sine', 'square', 'sawtooth', 'triangle'];
  class OscillatorNode extends AudioScheduledSourceNode {
    #type = 'sine'; #freq; #detune;
    constructor(ctx, o = {}) {
      super(ctx, KIND.oscillator, 0, 1);
      const ny = ctx.sampleRate / 2;
      this.#freq = this._param(0, 440, -ny, ny); this.#detune = this._param(1, 0, -153600, 153600);
      if (o.periodicWave) unsupported('PeriodicWave', 'OscillatorNode with a PeriodicWave');
      init(this, o, ['type', 'frequency', 'detune']);
    }
    get type() { return this.#type; }
    set type(v) {
      if (v === 'custom') throw domError("type: 'custom' needs setPeriodicWave", 'InvalidStateError');
      if (!WAVES.includes(v)) return;
      this.#type = v; this._attr(0, WAVES.indexOf(v));
    }
    get frequency() { return this.#freq; }
    get detune() { return this.#detune; }
    setPeriodicWave() { unsupported('PeriodicWave', 'OscillatorNode.setPeriodicWave'); }
  }

  const MODELS = ['linear', 'inverse', 'exponential'];
  class PannerNode extends AudioNode {
    #p; #model = 'HRTF'; #dist = 'inverse'; #ref = 1; #max = 10000; #roll = 1; #ci = 360; #co = 360; #cg = 0;
    constructor(ctx, o = {}) {
      super(ctx, KIND.panner, 1, 1, 2, 'clamped-max');
      const d = [0, 0, 0, 1, 0, 0];
      this.#p = d.map((v, i) => this._param(i, v));
      // Chrome's default is 'equalpower'; the spec's (and three.js's PositionalAudio) 'HRTF' is equal-power here.
      this.#model = 'equalpower'; this._attr(0, 0);
      init(this, o, ['panningModel', 'distanceModel', 'refDistance', 'maxDistance', 'rolloffFactor', 'coneInnerAngle', 'coneOuterAngle', 'coneOuterGain',
        'positionX', 'positionY', 'positionZ', 'orientationX', 'orientationY', 'orientationZ']);
    }
    set channelCount(v) { if (v > 2) throw domError('PannerNode channelCount is 1 or 2', 'NotSupportedError'); super.channelCount = v; }
    get channelCount() { return super.channelCount; }
    set channelCountMode(v) { if (v === 'max') throw domError("PannerNode channelCountMode is not 'max'", 'NotSupportedError'); super.channelCountMode = v; }
    get channelCountMode() { return super.channelCountMode; }
    get panningModel() { return this.#model; }
    set panningModel(v) { if (v !== 'HRTF' && v !== 'equalpower') return; this.#model = v; this._attr(0, v === 'HRTF' ? 1 : 0); }
    get distanceModel() { return this.#dist; }
    set distanceModel(v) { if (!MODELS.includes(v)) return; this.#dist = v; this._attr(1, MODELS.indexOf(v)); }
    get refDistance() { return this.#ref; }
    set refDistance(v) { if (finite(v, 'refDistance') < 0) throw new RangeError('refDistance is negative'); this.#ref = v; this._attr(2, v); }
    get maxDistance() { return this.#max; }
    set maxDistance(v) { if (!(finite(v, 'maxDistance') > 0)) throw new RangeError('maxDistance is not positive'); this.#max = v; this._attr(3, v); }
    get rolloffFactor() { return this.#roll; }
    set rolloffFactor(v) { if (finite(v, 'rolloffFactor') < 0) throw new RangeError('rolloffFactor is negative'); this.#roll = v; this._attr(4, v); }
    get coneInnerAngle() { return this.#ci; }
    set coneInnerAngle(v) { this.#ci = finite(v, 'coneInnerAngle'); this._attr(5, v); }
    get coneOuterAngle() { return this.#co; }
    set coneOuterAngle(v) { this.#co = finite(v, 'coneOuterAngle'); this._attr(6, v); }
    get coneOuterGain() { return this.#cg; }
    set coneOuterGain(v) { if (!(finite(v, 'coneOuterGain') >= 0 && v <= 1)) throw domError('coneOuterGain is outside [0, 1]', 'InvalidStateError'); this.#cg = v; this._attr(7, v); }
    get positionX() { return this.#p[0]; } get positionY() { return this.#p[1]; } get positionZ() { return this.#p[2]; }
    get orientationX() { return this.#p[3]; } get orientationY() { return this.#p[4]; } get orientationZ() { return this.#p[5]; }
    setPosition(x, y, z) { [x, y, z].forEach((v, i) => { this.#p[i].value = v; }); }
    setOrientation(x, y, z) { [x, y, z].forEach((v, i) => { this.#p[3 + i].value = v; }); }
  }

  class AnalyserNode extends AudioNode {
    #fft = 2048; #min = -100; #max = -30; #smooth = 0.8;
    constructor(ctx, o = {}) { super(ctx, KIND.analyser, 1, 1, 2, 'max'); init(this, o, ['fftSize', 'maxDecibels', 'minDecibels', 'smoothingTimeConstant']); }
    get fftSize() { return this.#fft; }
    set fftSize(v) {
      if (!(v >= 32 && v <= 32768) || (v & (v - 1)) !== 0) throw domError(`fftSize ${v} is not a power of 2 in [32, 32768]`, 'IndexSizeError');
      this.#fft = v; this._attr(0, v);
    }
    get frequencyBinCount() { return this.#fft / 2; }
    get minDecibels() { return this.#min; }
    set minDecibels(v) { if (!(v < this.#max)) throw domError('minDecibels is not below maxDecibels', 'IndexSizeError'); this.#min = v; this._attr(1, v); }
    get maxDecibels() { return this.#max; }
    set maxDecibels(v) { if (!(v > this.#min)) throw domError('maxDecibels is not above minDecibels', 'IndexSizeError'); this.#max = v; this._attr(2, v); }
    get smoothingTimeConstant() { return this.#smooth; }
    set smoothingTimeConstant(v) { if (!(v >= 0 && v <= 1)) throw domError('smoothingTimeConstant is outside [0, 1]', 'IndexSizeError'); this.#smooth = v; this._attr(3, v); }
    #read(kind, a, T) { if (!(a instanceof T)) throw new TypeError(`the array is not a ${T.name}`); A.analyser(this.context._id, this._id, kind, a); }
    getFloatFrequencyData(a) { this.#read(0, a, Float32Array); }
    getByteFrequencyData(a) { this.#read(1, a, Uint8Array); }
    getFloatTimeDomainData(a) { this.#read(2, a, Float32Array); }
    getByteTimeDomainData(a) { this.#read(3, a, Uint8Array); }
  }

  const FILTERS = ['lowpass', 'highpass', 'bandpass', 'lowshelf', 'highshelf', 'peaking', 'notch', 'allpass'];
  class BiquadFilterNode extends AudioNode {
    #type = 'lowpass'; #f; #d; #q; #g;
    constructor(ctx, o = {}) {
      super(ctx, KIND.biquad, 1, 1);
      this.#f = this._param(0, 350, 0, ctx.sampleRate / 2); this.#d = this._param(1, 0, -153600, 153600);
      this.#q = this._param(2, 1); this.#g = this._param(3, 0, -FLT, 1541);
      init(this, o, ['type', 'frequency', 'detune', 'Q', 'gain']);
    }
    get type() { return this.#type; }
    set type(v) { if (!FILTERS.includes(v)) return; this.#type = v; this._attr(0, FILTERS.indexOf(v)); }
    get frequency() { return this.#f; } get detune() { return this.#d; } get Q() { return this.#q; } get gain() { return this.#g; }
    getFrequencyResponse() { unsupported('getFrequencyResponse', 'BiquadFilterNode.getFrequencyResponse'); }
  }

  // Options of a node constructor: params take their value, attributes are set.
  function init(node, o, names) {
    if (o == null) return;
    for (const n of names) {
      if (o[n] === undefined) continue;
      const cur = node[n];
      if (cur instanceof AudioParam) cur.value = o[n]; else node[n] = o[n];
    }
    for (const n of ['channelCount', 'channelCountMode', 'channelInterpretation']) if (o[n] !== undefined) node[n] = o[n];
  }

  class AudioBuffer {
    #rate; #length; #data;
    constructor(o) {
      if (!o || typeof o !== 'object') throw new TypeError('AudioBuffer: the options are missing');
      const {numberOfChannels = 1, length, sampleRate} = o;
      if (!(numberOfChannels >= 1 && numberOfChannels <= 32)) throw domError(`numberOfChannels ${numberOfChannels} is out of range`, 'NotSupportedError');
      if (!(length >= 1)) throw domError(`length ${length} is not positive`, 'NotSupportedError');
      if (!(sampleRate >= 3000 && sampleRate <= 768000)) throw domError(`sampleRate ${sampleRate} is outside [3000, 768000]`, 'NotSupportedError');
      this.#rate = sampleRate; this.#length = length | 0;
      this.#data = o._channels ?? Array.from({length: numberOfChannels}, () => new Float32Array(this.#length));
    }
    get sampleRate() { return this.#rate; }
    get length() { return this.#length; }
    get duration() { return this.#length / this.#rate; }
    get numberOfChannels() { return this.#data.length; }
    getChannelData(c) { if (!(c >= 0 && c < this.#data.length)) throw domError(`channel ${c} is out of range`, 'IndexSizeError'); return this.#data[c]; }
    copyFromChannel(dst, c, start = 0) { const s = this.getChannelData(c); dst.set(s.subarray(start, start + Math.min(dst.length, s.length - start))); }
    copyToChannel(src, c, start = 0) { const d = this.getChannelData(c); d.set(src.subarray(0, Math.min(src.length, d.length - start)), start); }
    // Sources up-mix more than 2 channels by dropping them (listed): the engine mixes stereo.
    _channels() { return this.#data.slice(0, 2); }
  }

  let nextContext = 0;
  class BaseAudioContext extends EventTarget {
    _nextId = 1; _playing = new Set(); _state = 'running';
    #dest; #listener; #rate;
    constructor(id, channels) {
      super();
      if (new.target === BaseAudioContext) throw new TypeError('Illegal constructor');
      this._id = id;
      this.#rate = A.info(id).sampleRate;
      this.#dest = new AudioDestinationNode(this, channels);
      this.#listener = new AudioListener(this);
      contexts.add(this);
    }
    get sampleRate() { return this.#rate; }
    get currentTime() { return A.time(this._id); }
    get destination() { return this.#dest; }
    get listener() { return this.#listener; }
    get state() { return this._state; }
    get audioWorklet() { return unsupported('AudioWorklet', 'audioWorklet'); }
    _setState(s) { if (this._state === s) return; this._state = s; this.dispatchEvent(new Event('statechange')); }
    // ended events: polled once per engine frame (game.js) while a source plays.
    _poll() {
      const ids = A.ended(this._id);
      if (!ids) return;
      for (const node of [...this._playing]) {
        if (!ids.includes(node._id)) continue;
        this._playing.delete(node);
        try { node.dispatchEvent(new Event('ended')); } catch (e) { globalThis.__pageError?.(e); }
      }
    }
    createGain() { return new GainNode(this); }
    createBufferSource() { return new AudioBufferSourceNode(this); }
    createOscillator() { return new OscillatorNode(this); }
    createPanner() { return new PannerNode(this); }
    createAnalyser() { return new AnalyserNode(this); }
    createBiquadFilter() { return new BiquadFilterNode(this); }
    createBuffer(numberOfChannels, length, sampleRate) { return new AudioBuffer({numberOfChannels, length, sampleRate}); }
    decodeAudioData(data, ok, err) {
      return new Promise((resolve, reject) => {
        const fail = e => { if (typeof err === 'function') { try { err(e); } catch (x) { globalThis.__pageError?.(x); } } reject(e); };
        if (!(data instanceof ArrayBuffer)) { fail(new TypeError('decodeAudioData: the data is not an ArrayBuffer')); return; }
        // Like a browser, the bytes are taken (the ArrayBuffer is detached) and the result comes in a later task.
        const bytes = new Uint8Array(data.transfer ? data.transfer() : data.slice(0));
        setTimeout(() => {
          const r = A.decode(bytes, this.#rate);
          if (typeof r === 'string') { fail(domError(r, 'EncodingError')); return; }
          const ch = r.map(b => new Float32Array(b));
          const buffer = new AudioBuffer({numberOfChannels: ch.length, length: ch[0].length, sampleRate: this.#rate, _channels: ch});
          if (typeof ok === 'function') { try { ok(buffer); } catch (x) { globalThis.__pageError?.(x); } }
          resolve(buffer);
        }, 0);
      });
    }
  }
  handler(BaseAudioContext.prototype, 'statechange');
  for (const [m, n] of [['createConvolver', 'ConvolverNode'], ['createDelay', 'DelayNode'], ['createDynamicsCompressor', 'DynamicsCompressorNode'],
    ['createWaveShaper', 'WaveShaperNode'], ['createStereoPanner', 'StereoPannerNode'], ['createChannelSplitter', 'ChannelSplitterNode'],
    ['createChannelMerger', 'ChannelMergerNode'], ['createConstantSource', 'ConstantSourceNode'], ['createIIRFilter', 'IIRFilterNode'],
    ['createScriptProcessor', 'ScriptProcessorNode'], ['createPeriodicWave', 'PeriodicWave'], ['createMediaElementSource', 'MediaElementAudioSourceNode'],
    ['createMediaStreamSource', 'MediaStreamAudioSourceNode'], ['createMediaStreamDestination', 'MediaStreamAudioDestinationNode'],
    ['createMediaStreamTrackSource', 'MediaStreamTrackAudioSourceNode']])
    BaseAudioContext.prototype[m] = function () { unsupported(n, `${m} (${n})`); };

  class AudioContext extends BaseAudioContext {
    constructor(o = {}) {
      if (o.sampleRate !== undefined && !(o.sampleRate >= 3000 && o.sampleRate <= 768000)) throw domError(`sampleRate ${o.sampleRate} is outside [3000, 768000]`, 'NotSupportedError');
      if (o.sinkId) unsupported('sinkId', 'AudioContext sinkId');
      super(A.context(o.sampleRate ?? 0, false), 2);
      const info = A.info(this._id);
      if (info.error) console.warn(info.error);
      this._latency = info;
    }
    // No autoplay rule: the context runs from the start (a browser starts it 'suspended' until a user gesture).
    get baseLatency() { return this._latency.baseLatency; }
    get outputLatency() { return A.info(this._id).outputLatency; }
    getOutputTimestamp() { return {contextTime: this.currentTime, performanceTime: performance.now()}; }
    resume() { return this.#change('resume', 'running'); }
    suspend() { return this.#change('suspend', 'suspended'); }
    close() {
      if (this._state === 'closed') return Promise.reject(domError('the context is closed', 'InvalidStateError'));
      A.state(this._id, 'close'); contexts.delete(this);
      return new Promise(r => setTimeout(() => { this._setState('closed'); r(); }, 0));
    }
    #change(op, s) {
      if (this._state === 'closed') return Promise.reject(domError('the context is closed', 'InvalidStateError'));
      A.state(this._id, op);
      return new Promise(r => setTimeout(() => { this._setState(s); r(); }, 0));
    }
    createMediaElementSource() { unsupported('MediaElementAudioSourceNode', 'createMediaElementSource (an <audio> or <video> element as a source)'); }
  }

  // Renders on the page's thread when startRendering is called (the J22 check against Chrome's OfflineAudioContext),
  // up to each suspend(time) (rounded up to a quantum, as Chrome), where it waits for resume().
  class OfflineAudioContext extends BaseAudioContext {
    #length; #channels; #rendering = false; #done = 0; #suspends = new Map(); #resume = null;
    constructor(a, length, sampleRate) {
      const o = typeof a === 'object' ? a : {numberOfChannels: a, length, sampleRate};
      const channels = o.numberOfChannels ?? 1;
      if (!(channels >= 1 && channels <= 2)) { if (channels > 2 && channels <= 32) unsupported('numberOfChannels', `OfflineAudioContext with ${channels} channels`); throw domError('numberOfChannels is out of range', 'NotSupportedError'); }
      if (!(o.length >= 1)) throw domError('length is not positive', 'NotSupportedError');
      if (!(o.sampleRate >= 3000 && o.sampleRate <= 768000)) throw domError(`sampleRate ${o.sampleRate} is outside [3000, 768000]`, 'NotSupportedError');
      super(A.context(o.sampleRate, true), channels);
      this.#length = o.length | 0; this.#channels = channels; this._state = 'suspended';
    }
    get length() { return this.#length; }
    startRendering() {
      if (this.#rendering) return Promise.reject(domError('startRendering was already called', 'InvalidStateError'));
      this.#rendering = true; this._setState('running');
      return this.#render();
    }
    async #render() {
      const n = this.#length, L = new Float32Array(n), R = new Float32Array(n);
      for (;;) {
        const res = this.#suspends.get(this.#done);
        if (res) {
          this.#suspends.delete(this.#done); this._poll(); this._setState('suspended');
          await new Promise(r => { this.#resume = r; res(); });
        }
        if (this.#done >= n) break;
        let stop = n;
        for (const f of this.#suspends.keys()) if (f > this.#done && f < stop) stop = f;
        const [l, r] = A.render(this._id, stop - this.#done).map(b => new Float32Array(b));
        L.set(l, this.#done); R.set(r, this.#done); this.#done = stop;
        this._poll();
      }
      let ch;
      if (this.#channels === 1) { const m = new Float32Array(n); for (let i = 0; i < n; i++) m[i] = 0.5 * (L[i] + R[i]); ch = [m]; }
      else ch = [L, R];
      const buffer = new AudioBuffer({numberOfChannels: ch.length, length: n, sampleRate: this.sampleRate, _channels: ch});
      await new Promise(r => setTimeout(r, 0));
      this._setState('closed');
      const e = new Event('complete'); e.renderedBuffer = buffer;
      this.dispatchEvent(e);
      return buffer;
    }
    suspend(t) {
      if (typeof t !== 'number' || !Number.isFinite(t) || t < 0) return Promise.reject(new RangeError('suspend: the time is not a finite non-negative number'));
      const frame = Math.ceil(t * this.sampleRate / 128) * 128;
      if (frame >= this.#length) return Promise.reject(domError('suspend: the time is past the length', 'InvalidStateError'));
      if (this.#suspends.has(frame)) return Promise.reject(domError('suspend: a suspend is already at this time', 'InvalidStateError'));
      if (this.#rendering && frame <= this.#done && !(frame === this.#done && this.#resume === null)) return Promise.reject(domError('suspend: the time has passed', 'InvalidStateError'));
      return new Promise(r => this.#suspends.set(frame, r));
    }
    resume() {
      if (!this.#rendering) return Promise.reject(domError('resume: rendering has not started', 'InvalidStateError'));
      const r = this.#resume; this.#resume = null;
      if (r) { this._setState('running'); r(); }
      return Promise.resolve();
    }
  }
  handler(OfflineAudioContext.prototype, 'complete');

  Object.assign(win, {AudioContext, OfflineAudioContext, BaseAudioContext, AudioNode, AudioParam, AudioBuffer, AudioListener, AudioDestinationNode,
    AudioScheduledSourceNode, GainNode, AudioBufferSourceNode, OscillatorNode, PannerNode, AnalyserNode, BiquadFilterNode});
  for (const n of ['ConvolverNode', 'DelayNode', 'DynamicsCompressorNode', 'WaveShaperNode', 'StereoPannerNode', 'ChannelSplitterNode', 'ChannelMergerNode',
    'ConstantSourceNode', 'IIRFilterNode', 'ScriptProcessorNode', 'PeriodicWave', 'MediaElementAudioSourceNode', 'MediaStreamAudioSourceNode',
    'MediaStreamAudioDestinationNode', 'AudioWorkletNode'])
    win[n] = function () { unsupported(n); };
  return {tick() { for (const c of contexts) if (c._playing.size) c._poll(); }};
}
