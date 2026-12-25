// Elements with a state of their own that are neither fields nor media: <dialog>, <details>, <output>, <progress>, <meter>, <label>, <a>.
// The visible UI (Engine.Js.Game ui.js) draws them and presses them.
export function plainElements(Element) {
  const later = f => setTimeout(f, 0);
  const text = (C, p, attr = p.toLowerCase()) => Object.defineProperty(C.prototype, p, {get() { return this.getAttribute(attr) ?? ''; }, set(v) { this.setAttribute(attr, String(v)); }, enumerable: true, configurable: true});
  const flag = (C, p) => Object.defineProperty(C.prototype, p, {get() { return this.hasAttribute(p); }, set(v) { v ? this.setAttribute(p, '') : this.removeAttribute(p); }, enumerable: true, configurable: true});
  const toggled = (el, from) => {
    // Opened and closed in one task: one event, with where it began.
    if (el._toggling) return; el._toggling = from;
    later(() => { const oldState = el._toggling, newState = el.hasAttribute('open') ? 'open' : 'closed'; el._toggling = null; el.dispatchEvent(d => d.makeEvent('toggle', {oldState, newState, cancelable: false, bubbles: false})); });
  };

  class Dialog extends Element {
    constructor(doc, tag) { super(doc, tag); this.returnValue = ''; this._modal = false; this._before = null; }
    show() { if (this.open) { if (!this._modal) return; throw new DOMException("Failed to execute 'show' on 'HTMLDialogElement': The dialog is already open as modal.", 'InvalidStateError'); } this._open(false); }
    showModal() {
      const no = why => new DOMException(`Failed to execute 'showModal' on 'HTMLDialogElement': ${why}`, 'InvalidStateError');
      if (this.open) { if (this._modal) return; throw no('The dialog is already open as non-modal.'); }
      if (!this.isConnected) throw no('The element is not in a Document.');
      this._open(true);
    }
    _open(modal) {
      const d = this.ownerDocument; if (!this.dispatchEvent(d => d.makeEvent('beforetoggle', {oldState: 'closed', newState: 'open', bubbles: false})) || this.open || modal && !this.isConnected) return;
      toggled(this, 'closed'); this.setAttribute('open', ''); this._modal = modal; if (modal) { d._top.push(this); d._changed(); }
      // The focus: what asks for it, else the first in it that takes it, else the dialog; it goes back when the dialog closes.
      this._before = d.activeElement; const all = [...this._walk()], to = this.hasAttribute('autofocus') ? this : all.find(e => e.hasAttribute('autofocus') && d._canFocus(e)) ?? all.find(e => d._canFocus(e)) ?? this; d._focus(to);
    }
    close(value) { if (!this.open) return; if (value !== undefined) this.returnValue = String(value); this._close(); }
    requestClose(value) { if (this.open && this.dispatchEvent(d => d.makeEvent('cancel', {bubbles: false}))) this.close(value); }
    _close() {
      const d = this.ownerDocument; this.dispatchEvent(d => d.makeEvent('beforetoggle', {oldState: 'open', newState: 'closed', bubbles: false, cancelable: false})); if (!this.open) return;
      toggled(this, 'open'); this.removeAttribute('open'); this._gone(); const back = this._before; this._before = null;
      if (back && this.contains(d.activeElement)) d._focus(back !== d.body && d._canFocus(back) ? back : d.body);
      later(() => this.dispatchEvent(d => d.makeEvent('close', {bubbles: false, cancelable: false})));
    }
    // It is not in the top layer any more: closed, or taken out of the page.
    _gone() { const d = this.ownerDocument, k = d._top.indexOf(this); if (k >= 0) d._top.splice(k, 1); this._modal = false; }
  }
  flag(Dialog, 'open');

  class Details extends Element {
    setAttribute(n, v) { const was = this.hasAttribute('open'); super.setAttribute(n, v); if (n === 'open' && !was) this._turned('closed'); }
    removeAttribute(n) { const was = this.hasAttribute('open'); super.removeAttribute(n); if (n === 'open' && was) this._turned('open'); }
    // Those with the same name: one is open at a time.
    _turned(from) {
      toggled(this, from); const name = this.getAttribute('name'); if (from !== 'closed' || !name || !this.isConnected) return;
      for (const e of this.ownerDocument.getElementsByTagName('details')) if (e !== this && e.getAttribute('name') === name) e.removeAttribute('open');
    }
    get _summary() { return this.children.find(c => c.localName === 'summary') ?? null; }
  }
  flag(Details, 'open'); text(Details, 'name');

  class Output extends Element {
    get type() { return 'output'; } get form() { return this.closest('form'); } get value() { return this.textContent; }
    set value(v) { this._default ??= this.textContent; this.textContent = String(v); }
    get defaultValue() { return this._default ?? this.textContent; } set defaultValue(v) { if (this._default == null) this.textContent = String(v); else this._default = String(v); }
  }
  text(Output, 'name');

  const number = (el, n, initial) => { const v = parseFloat(el.getAttribute(n)); return Number.isFinite(v) ? v : initial; };
  const numeric = (C, p, get) => Object.defineProperty(C.prototype, p, {get, enumerable: true, configurable: true,
    set(v) { v = +v; if (!Number.isFinite(v)) throw new TypeError(`Failed to set the '${p}' property on '${C.kind}': The provided double value is non-finite.`); this.setAttribute(p, String(v)); }});
  class Progress extends Element { static kind = 'HTMLProgressElement'; get position() { return this.hasAttribute('value') ? this.value / this.max : -1; } }
  numeric(Progress, 'max', function () { const v = number(this, 'max', 1); return v > 0 ? v : 1; });
  numeric(Progress, 'value', function () { return Math.min(this.max, Math.max(0, number(this, 'value', 0))); });
  class Meter extends Element { static kind = 'HTMLMeterElement'; }
  const between = (v, a, b) => Math.max(a, Math.min(b, v));
  for (const [p, get] of Object.entries({
    min() { return number(this, 'min', 0); }, max() { return Math.max(this.min, number(this, 'max', 1)); }, value() { return between(number(this, 'value', 0), this.min, this.max); },
    low() { return between(number(this, 'low', this.min), this.min, this.max); }, high() { return between(number(this, 'high', this.max), this.low, this.max); }, optimum() { return between(number(this, 'optimum', (this.min + this.max) / 2), this.min, this.max); },
  })) numeric(Meter, p, get);

  const FIELDS = 'input,select,button,textarea,output,progress,meter';
  class Label extends Element {
    get control() { const id = this.getAttribute('for'), e = id === null ? this.querySelector(FIELDS) : this.ownerDocument.getElementById(id); return e?.matches(FIELDS) ? e : null; }
    get form() { return this.control?.form ?? null; }
  }
  text(Label, 'htmlFor', 'for');
  Object.defineProperty(Element.prototype, 'labels', {get() { return this.matches(FIELDS) ? this.ownerDocument.getElementsByTagName('label').filter(l => l.control === this) : undefined; }, configurable: true});

  class Anchor extends Element {
    get href() { const v = this.getAttribute('href'); if (v === null) return ''; try { return new URL(v, this.ownerDocument._baseUrl).href; } catch { return v; } } set href(v) { this.setAttribute('href', String(v)); }
    get text() { return this.textContent; } set text(v) { this.textContent = v; }
  }
  for (const p of ['target', 'rel', 'download']) text(Anchor, p);
  return {tags: {dialog: Dialog, details: Details, output: Output, progress: Progress, meter: Meter, label: Label, a: Anchor},
    names: {HTMLDialogElement: Dialog, HTMLDetailsElement: Details, HTMLOutputElement: Output, HTMLProgressElement: Progress, HTMLMeterElement: Meter, HTMLLabelElement: Label, HTMLAnchorElement: Anchor}};
}
