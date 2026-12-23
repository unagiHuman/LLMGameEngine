// Engine.Js.Game (J28): the browser's Gamepad API. C# (JsGamepads) writes the values before each frame into A.state:
// per gamepad [shown, change count, 4 axes, 17 buttons]. Objects are snapshots, as in Chrome: one made earlier keeps its
// values, so a page asks navigator.getGamepads() each frame.
const PLACES = 4, AXES = 4, BUTTONS = 17, STRIDE = 2 + AXES + BUTTONS, LONGEST = 5000;
export function installGamepads(win, A) {
  const S = A.state;
  const illegal = key => { if (key !== S) throw TypeError('Illegal constructor'); };
  class GamepadButton {
    constructor(key, value) { illegal(key); this.pressed = value >= A.pressedFrom; this.touched = value > 0; this.value = value; Object.freeze(this); }
  }
  class Gamepad {
    constructor(key, index, connected, timestamp, actuator) {
      illegal(key);
      const at = index * STRIDE + 2;
      this.id = 'Xbox 360 Controller (XInput STANDARD GAMEPAD)'; this.index = index; this.connected = connected; this.mapping = 'standard'; this.timestamp = timestamp;
      this.axes = Object.freeze(Array.from(S.subarray(at, at + AXES)));
      this.buttons = Object.freeze(Array.from(S.subarray(at + AXES, at + AXES + BUTTONS), v => new GamepadButton(S, v)));
      this.vibrationActuator = actuator; Object.freeze(this);
    }
  }
  // Motors: the page's time (update) starts and ends an effect; C# stops them when the focus or the page goes.
  class GamepadHapticActuator {
    #index; #effect = null;
    constructor(key, index) { illegal(key); this.#index = index; this.type = 'dual-rumble'; this.effects = Object.freeze(['dual-rumble']); }
    playEffect(type, params = {}) {
      if (type !== 'dual-rumble' && type !== 'trigger-rumble')
        return Promise.reject(TypeError(`Failed to execute 'playEffect' on 'GamepadHapticActuator': The provided value '${type}' is not a valid enum value of type GamepadHapticEffectType.`));
      const [duration, startDelay, strong, weak] = [params?.duration, params?.startDelay, params?.strongMagnitude, params?.weakMagnitude].map(v => v === undefined ? 0 : Number(v));
      if (![duration, startDelay, strong, weak].every(Number.isFinite)) return Promise.reject(TypeError("Failed to execute 'playEffect' on 'GamepadHapticActuator': The provided double value is non-finite."));
      if (duration < 0 || startDelay < 0 || duration + startDelay > LONGEST || strong < 0 || strong > 1 || weak < 0 || weak > 1) return Promise.resolve('invalid-parameter');
      if (type === 'trigger-rumble' || !known[this.#index]) return Promise.resolve('not-supported');
      this.#end('preempted', false);
      return new Promise(done => {
        this.#effect = {done, strong, weak, start: time + startDelay, end: time + startDelay + duration, on: false};
        this._step(S);
      });
    }
    reset() { this.#end('preempted', true); return Promise.resolve('complete'); }
    #end(result, stop) {
      const e = this.#effect; this.#effect = null;
      if (e?.on && stop) A.vibrate(this.#index, 0, 0);
      e?.done(result);
    }
    _step(key, gone) {
      illegal(key);
      const e = this.#effect; if (!e) return;
      if (gone || time >= e.end) this.#end(gone ? 'preempted' : 'complete', true);
      else if (!e.on && time >= e.start) { e.on = true; A.vibrate(this.#index, e.strong, e.weak); }
    }
  }
  class GamepadEvent {
    constructor(type, init = {}) { return Object.setPrototypeOf(win.document.makeEvent(String(type), {bubbles: !!init.bubbles, cancelable: !!init.cancelable, gamepad: init.gamepad ?? null}), GamepadEvent.prototype); }
  }
  for (const c of [Gamepad, GamepadButton, GamepadHapticActuator, GamepadEvent]) {
    Object.defineProperty(c.prototype, Symbol.toStringTag, {value: c.name, configurable: true});
    Object.defineProperty(win, c.name, {value: c, writable: true, configurable: true, enumerable: false});
  }
  Object.defineProperty(GamepadHapticActuator.prototype, '_step', {enumerable: false});

  let time = 0;
  const known = Array(PLACES).fill(false), changes = Array(PLACES).fill(-1), pads = Array(PLACES).fill(null), stamps = Array(PLACES).fill(0);
  const actuators = Array.from({length: PLACES}, (_, i) => new GamepadHapticActuator(S, i));
  const pad = i => pads[i] ??= new Gamepad(S, i, known[i], stamps[i], actuators[i]);
  Object.defineProperty(win.navigator, 'getGamepads', {value: function getGamepads() { return known.map((k, i) => k ? pad(i) : null); }, writable: true, configurable: true, enumerable: true});
  return {
    // Before the animation frame callbacks of time t.
    update(t) {
      time = t;
      let events = null;
      for (let i = 0; i < PLACES; i++) {
        const shown = S[i * STRIDE] === 1, change = S[i * STRIDE + 1];
        if (change !== changes[i]) { changes[i] = change; stamps[i] = t; pads[i] = null; }
        if (shown !== known[i]) { known[i] = shown; pads[i] = null; (events ??= []).push([shown ? 'gamepadconnected' : 'gamepaddisconnected', pad(i)]); if (!shown) pads[i] = null; }
        actuators[i]._step(S, !shown);
      }
      if (events) for (const [type, gamepad] of events) win.dispatchEvent(new GamepadEvent(type, {gamepad}));
    },
  };
}
