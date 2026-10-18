// Dependency-free logic smoke test. Does not replace a real browser playtest.
const fs = require('node:fs');
const vm = require('node:vm');
const assert = require('node:assert/strict');
const html = fs.readFileSync(__dirname + '/index.html', 'utf8');
const match = html.match(/<script>([\s\S]*?)<\/script>/);
assert(match, 'Missing game script');
const script = match[1].replace(
  'requestAnimationFrame(frame);\n})();',
  'window.__debug = () => world; requestAnimationFrame(frame);\n})();'
);
const elements = {};
function element(id) {
  return {
    id, textContent: '', style: {}, open: false, handlers: {},
    classList: { add() {}, remove() {} },
    addEventListener(name, fn) { this.handlers[name] = fn; },
    setPointerCapture() {},
    getBoundingClientRect() { return { left: 0, top: 0, width: 960, height: 540 }; },
    getContext() {
      return new Proxy({
        createLinearGradient() { return { addColorStop() {} }; },
        createRadialGradient() { return { addColorStop() {} }; }
      }, {
        get(target, key) { return key in target ? target[key] : () => {}; },
        set(target, key, value) { target[key] = value; return true; }
      });
    }
  };
}
let callback;
let time = 0;
const listeners = {};
const windowMock = { addEventListener(name, fn) { listeners[name] = fn; } };
vm.runInNewContext(script, {
  document: { getElementById(id) { return elements[id] ?? (elements[id] = element(id)); } },
  window: windowMock,
  performance: { now() { return time; } },
  requestAnimationFrame(fn) { callback = fn; },
  Math, Array, Set, console
});
function frames(count) {
  for (let i = 0; i < count; ++i) { time += 16; callback(time); }
}
frames(1);
elements.start.onclick();
assert.equal(windowMock.__debug().mode, 'reactive');
frames(10);
assert(Number(elements.time.textContent) < 90, 'Clock did not advance');
listeners.keydown({ code: 'KeyD', repeat: false, preventDefault() {} });
frames(20);
listeners.keyup({ code: 'KeyD' });
const click = elements.river.handlers;
click.pointermove({ pointerType: 'mouse', clientX: 690, clientY: 260 });
click.pointerdown({ pointerType: 'mouse', clientX: 690, clientY: 260 });
frames(12);
assert(windowMock.__debug().events.some(e => e.type === 'strike'));
assert(Number(elements.tries.textContent) > 0);
elements.report.onclick();
assert(elements['metrics-json'].textContent.includes('strike'));
elements['mode-off'].onclick();
frames(20);
assert.equal(windowMock.__debug().mode, 'calm');
assert.equal(windowMock.__debug().fish.alert, 0);
elements.reset.onclick();
assert.equal(windowMock.__debug().t, 0);
console.log('PASS: start, animation, movement, strike, telemetry, A/B and restart');
