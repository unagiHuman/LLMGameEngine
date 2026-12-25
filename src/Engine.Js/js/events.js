// The event classes of a page: new KeyboardEvent('keydown', {key: 'a'}), e instanceof PointerEvent. Event and CustomEvent are the
// host's (Node, or jsc/web.js), which its own EventTargets take; an event the engine makes (Document.makeEvent, page.js) is a plain
// object that gets the class of its type.
const HostEvent = globalThis.Event;
// name -> [what it extends, the fields of its init with what they are without it, its event types]
const KINDS = {
  UIEvent: [null, {detail: 0, view: null}, 'resize scroll select'],
  MouseEvent: ['UIEvent', {screenX: 0, screenY: 0, clientX: 0, clientY: 0, movementX: 0, movementY: 0, ctrlKey: false, shiftKey: false, altKey: false, metaKey: false, button: 0, buttons: 0, relatedTarget: null},
    'mousedown mouseup mousemove mouseover mouseout mouseenter mouseleave dblclick'],
  PointerEvent: ['MouseEvent', {pointerId: 0, width: 1, height: 1, pressure: 0, tangentialPressure: 0, tiltX: 0, tiltY: 0, twist: 0, pointerType: '', isPrimary: false},
    'click auxclick contextmenu pointerdown pointerup pointermove pointercancel pointerover pointerout pointerenter pointerleave gotpointercapture lostpointercapture'],
  WheelEvent: ['MouseEvent', {deltaX: 0, deltaY: 0, deltaZ: 0, deltaMode: 0}, 'wheel'],
  DragEvent: ['MouseEvent', {dataTransfer: null}, ''],
  KeyboardEvent: ['UIEvent', {key: '', code: '', location: 0, repeat: false, isComposing: false, ctrlKey: false, shiftKey: false, altKey: false, metaKey: false, keyCode: 0, charCode: 0, which: 0}, 'keydown keyup keypress'],
  InputEvent: ['UIEvent', {data: null, isComposing: false, inputType: '', dataTransfer: null}, 'beforeinput'],
  CompositionEvent: ['UIEvent', {data: ''}, 'compositionstart compositionupdate compositionend'],
  FocusEvent: ['UIEvent', {relatedTarget: null}, 'focus blur focusin focusout'],
  SubmitEvent: [null, {submitter: null}, 'submit'],
  ToggleEvent: [null, {oldState: '', newState: ''}, 'toggle beforetoggle'],
  TransitionEvent: [null, {propertyName: '', elapsedTime: 0, pseudoElement: ''}, 'transitionrun transitionstart transitionend transitioncancel'],
  AnimationEvent: [null, {animationName: '', elapsedTime: 0, pseudoElement: ''}, 'animationstart animationiteration animationend animationcancel'],
};
const put = (o, k, value) => Object.defineProperty(o, k, {value, writable: true, configurable: true, enumerable: true});
// What the host's class reads of its own events only.
const old = {srcElement: {get() { return this.target; }}, returnValue: {get() { return !this.defaultPrevented; }, set(v) { if (!v) this.preventDefault(); }}, cancelBubble: {get() { return this._stopped; }, set(v) { if (v) this.stopPropagation(); }}, composed: {value: true}};
const own = P => Object.create(P, old);
export const eventClasses = {};
const classOf = new Map(); // event type -> prototype
for (const [name, [parent, fields, types]] of Object.entries(KINDS)) {
  const Base = parent ? eventClasses[parent] : HostEvent;
  const C = {[name]: class extends Base {
    constructor(type, init = {}) { if (!arguments.length) throw new TypeError(`Failed to construct '${name}': 1 argument required, but only 0 present.`); super(type, init); for (const k in fields) put(this, k, init?.[k] ?? fields[k]); }
  }}[name];
  eventClasses[name] = C; for (const t of types.split(' ')) if (t) classOf.set(t, own(C.prototype));
}
const modifiers = {getModifierState(k) { return !!{Control: this.ctrlKey, Shift: this.shiftKey, Alt: this.altKey, Meta: this.metaKey}[k]; }};
Object.assign(eventClasses.KeyboardEvent.prototype, modifiers); Object.assign(eventClasses.MouseEvent.prototype, modifiers);
// What a mouse event works out from the others, for one the page made (the engine's have pageX and offsetX of their own).
for (const [k, from] of [['x', 'clientX'], ['y', 'clientY'], ['pageX', 'clientX'], ['pageY', 'clientY'], ['offsetX', 'clientX'], ['offsetY', 'clientY']])
  Object.defineProperty(eventClasses.MouseEvent.prototype, k, {get() { return this[from]; }, set(v) { put(this, k, v); }, configurable: true});

// The class for an event object of the engine; 'input' is an InputEvent only where it is typed text.
const typed = own(eventClasses.InputEvent.prototype), other = own(HostEvent.prototype);
export function dress(ev) { const p = ev.type === 'input' && 'inputType' in ev ? typed : classOf.get(ev.type) ?? other; return Object.setPrototypeOf(ev, p); }

// An event the page made, ready for the page's tree: what a dispatch sets on it is read-only in the host's class.
export function readied(ev) {
  if (!ev || typeof ev !== 'object' || typeof ev.type !== 'string') throw new TypeError("Failed to execute 'dispatchEvent' on 'EventTarget': parameter 1 is not of type 'Event'.");
  if (Object.hasOwn(ev, '_stopped') && !Object.hasOwn(ev, '_own')) return ev; // the engine's
  if (ev._own) { ev._stopped = ev._immediate = false; return ev; }
  if (!(ev instanceof HostEvent)) return Object.assign(ev, {_stopped: false, _immediate: false}); // a plain object
  const set = (k, value) => Object.defineProperty(ev, k, {value, writable: true, configurable: true});
  for (const k of ['target', 'currentTarget', '_path']) set(k, null); set('eventPhase', 0); set('_own', true); set('_stopped', false); set('_immediate', false);
  set('stopPropagation', () => { ev._stopped = true; }); set('stopImmediatePropagation', () => { ev._stopped = ev._immediate = true; }); set('composedPath', () => ev._path ?? []);
  return ev;
}
