// Engine.Js.Game: text fields (<input> of the text kinds, <textarea>): editing with the keyboard, the mouse, the clipboard and the
// input method, as Chrome on Windows does it, and their drawing. ui.js calls it with the boxes and styles it worked out; the
// window's part (typed text, compositions, the place of the candidate list) comes through page.js and `host`.
// Positions are UTF-16 offsets in the value. el._sel = [anchor, focus] (page.js).
import {pieces} from './linebreak.js';

const KINDS = new Set(['text', 'search', 'tel', 'url', 'email', 'password', 'number']);
export const isField = el => el.localName === 'textarea' || el.localName === 'input' && KINDS.has(el.type);
const NEWLINE = /\r\n|\r|\n/g, BLINK = 500, CARET = 1;
const segments = kind => { try { return new Intl.Segmenter(undefined, {granularity: kind}); } catch { return null; } };
const graphemes = segments('grapheme'), wordSegments = segments('word');
const marks = (t, by) => { const out = [0]; if (by) for (const s of by.segment(t)) out.push(s.index + s.segment.length); else for (const c of t) out.push(out.at(-1) + c.length); return out; };

export function editor({document, win, box, advances, height, rest, font = () => 0, note, clipboard, textInput, click}) {
  const states = new WeakMap(); // field -> {undo, redo, told: the value of the last change event, sx, sy, goal, up, reveal}
  const stateOf = el => { let s = states.get(el); if (!s) states.set(el, s = {undo: [], redo: [], told: null, sx: 0, sy: 0, goal: null, up: false, reveal: false}); return s; };
  const many = el => el.localName === 'textarea', raw = el => many(el) ? el.value : el._value ?? el.value;
  const editable = el => !el.hasAttribute('readonly') && !el.hasAttribute('disabled');
  const selection = el => { const n = raw(el).length, [a, b] = el._sel ?? [0, 0]; return [Math.min(a, n), Math.min(b, n)]; };
  const send = (el, type, props) => el.dispatchEvent(d => d.makeEvent(type, props));
  let since = 0, clock = 0, comp = null, deaf = false, blocked = false, keyboard = true, space = null, drag = null, windowOn = true;
  const active = () => { const el = document.activeElement; return el && isField(el) ? el : null; };
  const awake = el => { since = clock; stateOf(el).reveal = true; };
  function select(el, a, b, {goal = null, up = false, mouse = false} = {}) {
    const s = stateOf(el); el._select(a, b); el._mouse = mouse; s.goal = goal; s.up = up; s.open = false; awake(el);
  }

  // ---------- lines ----------
  const shown = el => el.type === 'password' ? '\u2022'.repeat(raw(el).length) : raw(el);
  // The x of each offset in t, 0 first.
  const laid = new Map();
  function xs(t, s) {
    const ls = +s['letter-spacing'] || 0, key = s['font-size'] + '|' + s['font-weight'] + '|' + font(s, t) + '|' + ls + '|' + t; let r = laid.get(key);
    if (!r) { if (laid.size > 400) laid.clear(); r = advances(t, s); if (ls) { let n = 0; r = r.map((x, i) => i && r[i] !== r[i - 1] ? x + ls * ++n : x + ls * n); } laid.set(key, r); }
    return r;
  }
  // [{from, to, x: the offsets' x in the paragraph, at: the paragraph's start}]; a <textarea> wraps at w, spaces hang over the edge.
  function linesOf(el, s, w) {
    const t = shown(el), st = stateOf(el), wrap = many(el) && el.getAttribute('wrap') !== 'off' && !/^(pre|nowrap)$/.test(s['white-space']), key = [w, wrap, s['font-size'], s['font-weight'], font(s, t), s['letter-spacing'], t].join('|');
    if (st.key === key) return st.lines;
    const out = []; let at = 0;
    for (const p of many(el) ? t.split('\n') : [t]) {
      const x = xs(p, s); let from = 0;
      let next = 0;
      if (wrap && x[p.length] > w) for (const word of pieces(p, s['word-break'], true)) {
        const m = {0: word, index: next}; next += word.length;
        if (/^[ \t]/.test(m[0]) || x[m.index + m[0].length] - x[from] <= w + .01) continue;
        if (m.index > from) { out.push({from: at + from, to: at + m.index, x, at, soft: true}); from = m.index; }
        if (x[m.index + m[0].length] - x[from] > w + .01) for (const k of marks(m[0], graphemes)) if (k && x[m.index + k] - x[from] > w + .01) { // a word wider than the field
          const last = marks(m[0], graphemes).findLast(j => j < k && m.index + j > from); if (last === undefined) continue;
          out.push({from: at + from, to: at + m.index + last, x, at, soft: true}); from = m.index + last;
        }
      }
      out.push({from: at + from, to: at + p.length, x, at}); at += p.length + 1;
    }
    st.key = key; return st.lines = out;
  }
  const xIn = (l, i) => l.x[Math.min(Math.max(i, l.from), l.to) - l.at] - l.x[l.from - l.at];
  // The line an offset is on; up: at a wrap, the end of the upper line.
  const lineAt = (lines, i, up) => { let k = lines.length - 1; while (k > 0 && lines[k].from > i) k--; return up && k > 0 && lines[k].from === i && lines[k - 1].soft ? k - 1 : k; };
  function offsetAt(el, l, x) {
    const x0 = l.x[l.from - l.at], cuts = marks(shown(el).slice(l.from, l.to), el.type === 'password' ? null : graphemes);
    for (let k = 1; k < cuts.length; k++) { const a = l.x[l.from - l.at + cuts[k - 1]] - x0, b = l.x[l.from - l.at + cuts[k]] - x0; if (x < (a + b) / 2) return l.from + cuts[k - 1]; }
    return l.to;
  }
  // Where the text is: the content box, the line height, the lines and how far a short line is moved by text-align.
  // spin: the room a browser keeps for a number's arrows.
  function geometry(el) {
    const b = box(el); if (!b) return null; const s = b.s, lh = height(s), x = b.x + b.bd[3] + b.pd[3], spin = el.type === 'number' && !/textfield|none/.test(s.appearance ?? '') ? 15 : 0, w = Math.max(0, b.w - b.bd[1] - b.bd[3] - b.pd[1] - b.pd[3] - spin), y = b.y + b.bd[0] + b.pd[0], h = Math.max(0, b.h - b.bd[0] - b.bd[2] - b.pd[0] - b.pd[2]);
    const bar = many(el) ? 15 : 0; let lines = linesOf(el, s, w); const over = many(el) && lines.length * lh > h + .5; if (over) lines = linesOf(el, s, Math.max(1, w - bar));
    const room = over ? w - bar : w, align = s['text-align'], top = many(el) ? y : y + (h - lh) / 2;
    const shift = l => { const free = room - xIn(l, l.to); return free <= 0 ? 0 : align === 'center' ? free / 2 : align === 'right' || align === 'end' ? free : 0; };
    return {b, s, lh, x, y, w: room, h, top, lines, over, shift};
  }
  function scroll(el, g) {
    const st = stateOf(el), [, f] = selection(el), k = lineAt(g.lines, f, st.up), l = g.lines[k], x = g.shift(l) + xIn(l, f);
    if (st.reveal) { st.reveal = false; if (x - st.sx > g.w - CARET) st.sx = x - g.w + CARET; if (x < st.sx) st.sx = many(el) ? x : Math.max(0, x - g.w * .1); if ((k + 1) * g.lh - st.sy > g.h) st.sy = (k + 1) * g.lh - g.h; if (k * g.lh < st.sy) st.sy = k * g.lh; }
    if (document.activeElement !== el && !many(el)) st.sx = 0;
    const wide = Math.max(...g.lines.map(l => xIn(l, l.to))) + CARET; st.sx = Math.max(0, Math.min(st.sx, wide - g.w)); st.sy = many(el) ? Math.max(0, Math.min(st.sy, g.lines.length * g.lh - g.h)) : 0;
    return {st, k, l, x};
  }

  // ---------- changes ----------
  function cut(t, room) { if (t.length <= room) return t; return t.slice(0, marks(t, graphemes).findLast(k => k <= Math.max(0, room))); }
  const room = (el, a, b) => { const m = parseInt(el.getAttribute('maxlength')); return m >= 0 && el.type !== 'number' ? Math.max(0, m - (raw(el).length - (b - a))) : Infinity; };
  function write(el, value, a, b) { el._value = value; el._typed = true; const s = stateOf(el), open = s.open; el._select(a, b); s.open = open; el._mouse = false; s.goal = null; s.up = false; awake(el); }
  function remember(el, kind, before, sel, joined) {
    const s = stateOf(el), last = s.undo.at(-1), after = [raw(el), selection(el)];
    if (joined && s.open && last?.kind === kind) last.after = after; else { s.undo.push({kind, before: [before, sel], after}); if (s.undo.length > 200) s.undo.shift(); }
    s.redo.length = 0; s.open = true;
  }
  // Replaces [a, b) with t, between 'beforeinput' and 'input'. told: the text named in the events.
  function replace(el, a, b, t, type, {kind = type, told = t, data = t || null, joined = false} = {}) {
    if (!send(el, 'beforeinput', {inputType: type, data: told || null, isComposing: false})) return false;
    if (document.activeElement !== el || !editable(el)) return false;
    const before = raw(el), sel = selection(el); t = many(el) ? t.replace(NEWLINE, '\n') : t.replace(NEWLINE, ' ');
    if (el.type === 'number') t = t.replace(/[^\d.eE+-]/g, ''); const had = t; t = cut(t, room(el, a, b)); if (!t && a === b) return false;
    write(el, before.slice(0, a) + t + before.slice(b), a + t.length, a + t.length); remember(el, kind, before, sel, joined);
    send(el, 'input', {inputType: type, data: data === null ? null : had === t && type !== 'insertFromPaste' ? data : t, isComposing: false, cancelable: false}); return true;
  }
  const insert = (el, t, type = 'insertText', o) => { const [a, b] = selection(el).sort((x, y) => x - y); return replace(el, a, b, t, type, o); };
  function history(el, from, to, type) {
    const s = stateOf(el), e = s[from].at(-1); if (!e || !editable(el)) return;
    if (!send(el, 'beforeinput', {inputType: type, data: null, isComposing: false})) return;
    s[from].pop(); s[to].push(e); const [v, [a, b]] = from === 'undo' ? e.before : e.after; write(el, v, a, b); s.open = false;
    send(el, 'input', {inputType: type, data: null, isComposing: false, cancelable: false});
  }
  function change(el) { const s = stateOf(el), v = raw(el); if (s.told !== null && s.told !== v) { s.told = v; send(el, 'change', {cancelable: false}); } }

  // ---------- moves ----------
  // The starts of words and marks (Chrome on Windows stops where the next one begins), and the ends 0 and length.
  function stops(t) {
    const out = [0]; if (!wordSegments) { for (const m of t.matchAll(/[\p{L}\p{N}_]+|[^\p{L}\p{N}_\s]+/gu)) out.push(m.index); out.push(t.length); return out; }
    for (const s of wordSegments.segment(t)) if (s.segment.trim()) { let k = s.index; for (const part of s.segment.split(/([.:])/)) { if (part) out.push(k); k += part.length; } } // ICU keeps "a.b" as one word, Chrome does not
    out.push(t.length); return [...new Set(out)];
  }
  const wordBreak = (el, i, by) => { const t = shown(el); if (el.type === 'password') return by < 0 ? 0 : t.length; const l = stops(t); return by < 0 ? l.findLast(k => k < i) ?? 0 : l.find(k => k > i) ?? t.length; };
  const charBreak = (el, i, by) => { const t = shown(el), l = marks(t, el.type === 'password' ? null : graphemes); return by < 0 ? l.findLast(k => k < i) ?? 0 : l.find(k => k > i) ?? t.length; };
  const paragraph = (el, i) => { const t = raw(el); if (!many(el)) return [0, t.length]; const e = t.indexOf('\n', i); return [t.lastIndexOf('\n', i - 1) + 1, e < 0 ? t.length : e + 1]; };
  // Up and down keep the x they started from.
  function vertical(el, by) {
    const n = raw(el).length, [, f] = selection(el); if (!many(el)) return [by < 0 ? 0 : n, null];
    const g = geometry(el); if (!g) return [f, null]; const st = stateOf(el), k = lineAt(g.lines, f, st.up), l = g.lines[k], goal = st.goal ?? g.shift(l) + xIn(l, f), to = Math.max(0, Math.min(g.lines.length - 1, k + by));
    if (to === k) return [by < 0 ? 0 : n, goal]; const m = g.lines[to], at = offsetAt(el, m, goal - g.shift(m)); return [at, goal, m.soft && at === m.to];
  }
  function step(el, by) {
    const at = k => { const v = parseFloat(el.getAttribute(k)); return Number.isFinite(v) ? v : null; }, st = el.getAttribute('step') === 'any' ? 1 : at('step') > 0 ? at('step') : 1, lo = at('min'), hi = at('max'), v = parseFloat(el.value) || 0, base = lo ?? 0, q = (v - base) / st;
    let to = base + (Math.abs(q - Math.round(q)) < 1e-9 ? Math.round(q) + by : by > 0 ? Math.ceil(q) : Math.floor(q)) * st; if (hi !== null && to > hi) to = base + Math.floor((hi - base) / st + 1e-9) * st; if (lo !== null && to < lo) to = lo;
    const t = String(+to.toFixed(10)); if (t === el.value || by > 0 && to < v || by < 0 && to > v) return;
    if (!send(el, 'beforeinput', {inputType: 'insertText', data: t, isComposing: false})) return;
    const before = raw(el), sel = selection(el); write(el, t, t.length, t.length); remember(el, 'step', before, sel); stateOf(el).told = t; send(el, 'input', {cancelable: false}); send(el, 'change', {cancelable: false});
  }

  // ---------- the clipboard ----------
  function carry(type, el, own) {
    const data = {}, dt = {types: type === 'paste' ? ['text/plain'] : [], getData: k => /^text(\/plain)?$/i.test(k) ? data.text ?? '' : '', setData(k, v) { if (/^text(\/plain)?$/i.test(k)) { data.text = String(v); if (!this.types.length) this.types.push('text/plain'); } }, clearData() { delete data.text; }, items: [], files: []};
    if (type === 'paste') data.text = clipboard.read(); const go = send(el, type, {clipboardData: dt}); if (type !== 'paste' && !go && data.text !== undefined) clipboard.write(data.text);
    if (go) own?.(data.text ?? '');
  }
  function copy(el, type) {
    const [a, b] = selection(el).sort((x, y) => x - y); if (el.type === 'password') return;
    carry(type, el, () => { if (a === b) return; clipboard.write(raw(el).slice(a, b).replace(/\n/g, '\r\n')); if (type === 'cut' && editable(el)) replace(el, a, b, '', 'deleteByCut', {data: null}); });
  }
  const paste = el => carry('paste', el, t => { if (editable(el) && t) insert(el, t, 'insertFromPaste', {told: t}); });

  // ---------- keys ----------
  function erase(el, by, word) {
    let [a, b] = selection(el).sort((x, y) => x - y); if (!editable(el)) return; const one = a === b;
    if (one) { const to = (word ? wordBreak : charBreak)(el, a, by); if (to === a) return; a = Math.min(a, to); b = Math.max(b, to); }
    const where = by < 0 ? 'Backward' : 'Forward', type = one && word ? 'deleteWord' + where : 'deleteContent' + where; replace(el, a, b, '', type, {data: null, joined: one, kind: 'erase' + by});
  }
  function move(el, to, shift, o) { const [a] = selection(el); select(el, shift ? a : to, to, o); }
  // Returns true when the key did something here (the page sees the event either way).
  function fieldKey(el, e) {
    const ctrl = e.ctrlKey && !e.altKey, shift = e.shiftKey, [a, f] = selection(el), n = raw(el).length, lo = Math.min(a, f), hi = Math.max(a, f), letter = ctrl && /^Key[A-Z]$/.test(e.code) ? (/^[a-z]$/i.test(e.key) ? e.key.toLowerCase() : e.code[3].toLowerCase()) : '';
    if (e.altKey && !e.ctrlKey || e.metaKey) return;
    switch (letter) {
      case 'a': return select(el, 0, n); case 'c': return copy(el, 'copy'); case 'x': return copy(el, 'cut'); case 'v': return paste(el);
      case 'z': return shift ? history(el, 'redo', 'undo', 'historyRedo') : history(el, 'undo', 'redo', 'historyUndo'); case 'y': return history(el, 'redo', 'undo', 'historyRedo');
    }
    switch (e.key) {
      case 'ArrowLeft': return move(el, !shift && !ctrl && lo !== hi ? lo : (ctrl ? wordBreak : charBreak)(el, f, -1), shift);
      case 'ArrowRight': return move(el, !shift && !ctrl && lo !== hi ? hi : (ctrl ? wordBreak : charBreak)(el, f, 1), shift);
      case 'ArrowUp': case 'ArrowDown': { const by = e.key === 'ArrowUp' ? -1 : 1; if (el.type === 'number') return editable(el) ? step(el, -by) : undefined; const [to, goal, up] = vertical(el, by); return move(el, to, shift, {goal, up}); }
      case 'PageUp': case 'PageDown': { const g = many(el) && geometry(el); if (!g) return; const [to, goal, up] = vertical(el, (e.key === 'PageUp' ? -1 : 1) * Math.max(1, Math.floor(g.h / g.lh) - 1)); return move(el, to, shift, {goal, up}); }
      case 'Home': case 'End': {
        const home = e.key === 'Home'; if (ctrl || !many(el)) return move(el, home ? 0 : n, shift); const g = geometry(el); if (!g) return;
        const l = g.lines[lineAt(g.lines, f, stateOf(el).up)]; return move(el, home ? l.from : l.to, shift, {up: !home && !!l.soft});
      }
      case 'Backspace': return erase(el, -1, ctrl);
      case 'Delete': if (shift) return copy(el, 'cut'); return erase(el, 1, ctrl);
      case 'Insert': return ctrl ? copy(el, 'copy') : shift ? paste(el) : undefined;
      case 'Enter':
        if (many(el)) { if (editable(el)) insert(el, '\n', 'insertLineBreak', {told: null, data: null}); return; }
        if (editable(el) && !send(el, 'beforeinput', {inputType: 'insertLineBreak', data: null, isComposing: false})) return;
        change(el); return submit(el);
    }
  }
  // Enter in a one-line field: the form's button is pressed, or the form is sent when it has none and one field.
  function submit(el) {
    const form = el.form; if (!form) return; const l = form._controls(), b = l.find(e => (e.localName === 'button' || e.localName === 'input') && (e.type === 'submit' || e.type === 'image'));
    if (b) { if (!b.hasAttribute('disabled')) click(b); } else if (l.filter(isField).filter(e => !many(e)).length <= 1) form.requestSubmit();
  }
  function tab(back) {
    const l = [...document.documentElement._walk()].filter(e => e.tabIndex >= 0 && document._canFocus(e) && !(e.localName === 'input' && e.type === 'radio' && !e.checked && e.getAttribute('name') && document.getElementsByTagName('input').some(o => o !== e && o.type === 'radio' && o.checked && o.getAttribute('name') === e.getAttribute('name') && o.form === e.form)));
    const list = [...l.filter(e => e.tabIndex > 0).sort((a, b) => a.tabIndex - b.tabIndex), ...l.filter(e => e.tabIndex === 0)], at = list.indexOf(document.activeElement), to = at < 0 ? list.at(back ? -1 : 0) : list[at + (back ? -1 : 1)];
    if (!to) return document._focus(document.body); to.focus(); if (document.activeElement === to && isField(to) && !many(to)) select(to, 0, raw(to).length);
  }
  const pressable = el => el.localName === 'button' || el.localName === 'summary' || el.localName === 'input' && ['button', 'submit', 'reset', 'checkbox', 'radio'].includes(el.type);
  function key(e, prevented) {
    const down = e.type === 'keydown', el = document.activeElement;
    if (!down) { const s = space; if (e.code === 'Space') space = null; if (s && e.code === 'Space' && s === el && !prevented) click(s); blocked = false; return; }
    keyboard = true; blocked = prevented; if (prevented || e.key === 'Process' || comp) return;
    if (e.key === 'Tab' && !e.ctrlKey && !e.altKey && !e.metaKey) return tab(e.shiftKey);
    if (!el || el === document.body) return; if (isField(el)) return fieldKey(el, e); if (e.ctrlKey || e.altKey || e.metaKey) return;
    if (e.key === 'Enter') { if (el.localName === 'a' || pressable(el) && !['checkbox', 'radio'].includes(el.type)) click(el); else if (el.localName === 'input') submit(el); } else if (e.key === ' ' && pressable(el) && !e.repeat) space = el;
  }
  // What a key typed, after its keydown.
  function text(t) {
    const el = active(); if (!el || blocked || comp || !(t = t.replace(/[\x00-\x1f\x7f]/g, ''))) return; deaf = false;
    if (el.hasAttribute('disabled')) return; insert(el, t, 'insertText', {joined: true, kind: 'type'});
  }

  // ---------- the input method ----------
  // {kind: 'start' | 'update' | 'commit' | 'end', text, caret, target: [from, to]}. The text being composed is in the value.
  function compose(m) {
    if (m.kind === 'start') { deaf = false; return; } if (deaf) return; const el = active();
    if (!comp) {
      if (m.kind === 'end' || !el || !editable(el) || !m.text) return; if (m.kind === 'commit') { blocked = false; return void insert(el, m.text); }
      const [a, b] = selection(el).sort((x, y) => x - y), v = raw(el); comp = {el, a, n: b - a, text: '', before: v, sel: selection(el), target: null};
      send(el, 'compositionstart', {data: v.slice(a, b)}); if (!comp) return;
    }
    if (m.kind === 'end') { if (comp.text) put(''); return finish(); }
    if (m.kind === 'commit') put(m.text, true); else put(m.text, false, m.caret, m.target); if (m.kind === 'commit' || !m.text) finish();
  }
  function put(t, last, caret = t.length, target = null) {
    const {el, a} = comp, data = t; send(el, 'compositionupdate', {data, cancelable: false}); if (!comp) return; send(el, 'beforeinput', {inputType: 'insertCompositionText', data, isComposing: true, cancelable: false}); if (!comp) return;
    const v = raw(el); if (last) t = cut(t.replace(NEWLINE, many(el) ? '\n' : ' '), room(el, a, a + comp.n)); if (el.type === 'number' && last) t = t.normalize('NFKC').replace(/[^\d.eE+-]/g, '');
    write(el, v.slice(0, a) + t + v.slice(a + comp.n), a + Math.min(caret, t.length), a + Math.min(caret, t.length)); comp.n = t.length; comp.text = t; comp.said = data; comp.target = target;
    send(el, 'input', {inputType: 'insertCompositionText', data: t || (last ? '' : null), isComposing: true, cancelable: false});
  }
  function finish() {
    if (!comp) return; const {el, before, sel, said} = comp; comp = null; if (raw(el) !== before) { remember(el, 'ime', before, sel); stateOf(el).open = false; } send(el, 'compositionend', {data: said ?? '', cancelable: false});
  }
  // The page or the mouse ends a composition: its text stays, and the input method starts anew.
  function settle(whole) { if (!comp) return; const c = comp; if (whole) put(c.text, true); else if (room(c.el, c.a, c.a + c.n) < c.n) { const v = raw(c.el), t = cut(c.text, room(c.el, c.a, c.a + c.n)); write(c.el, v.slice(0, c.a) + t + v.slice(c.a + c.n), c.a + t.length, c.a + t.length); } deaf = true; textInput?.('cancel', 0, 0, 0); told = ''; finish(); }

  // ---------- the mouse ----------
  function place(el, x, y) { const g = geometry(el); if (!g) return null; const {st} = scroll(el, g), k = many(el) ? Math.max(0, Math.min(g.lines.length - 1, Math.floor((y - g.top + st.sy) / g.lh))) : 0, l = g.lines[k], at = offsetAt(el, l, x - g.x + st.sx - g.shift(l)); return {at, up: !!l.soft && at === l.to}; }
  const word = (el, i) => { const l = el.type === 'password' ? [0, raw(el).length] : stops(raw(el)), k = l.findLastIndex(v => v <= i && v < (l.at(-1) || 1)); return [l[Math.max(0, k)], l[k + 1] ?? l.at(-1)]; };
  function press(el, x, y, count, shift) {
    keyboard = false; if (comp) settle(true); const p = place(el, x, y); if (!p) return; const n = (count - 1) % 3 + 1, [a] = selection(el), own = n === 3 ? paragraph(el, p.at) : n === 2 ? word(el, p.at) : [p.at, p.at];
    if (shift && n === 1) { select(el, a, p.at, {up: p.up, mouse: true}); drag = {el, n, own: [a, a]}; } else { select(el, ...own, {up: p.up, mouse: true}); drag = {el, n, own}; }
  }
  function pull(x, y) {
    if (!drag) return; const {el, n, own} = drag, p = place(el, x, y); if (!p) return; if (p.at !== own[0]) drag.moved = true; const to = n === 1 ? [p.at, p.at] : n === 2 ? word(el, p.at) : paragraph(el, p.at);
    if (to[0] < own[0]) select(el, own[1], to[0], {mouse: true}); else select(el, own[0], Math.max(own[1], to[1]), {up: p.up, mouse: true});
  }
  // The wheel over a <textarea>: true when it moved.
  function wheel(el, dy) { const g = many(el) && geometry(el); if (!g) return false; const st = stateOf(el), was = st.sy; st.sy = Math.max(0, Math.min(was + dy, g.lines.length * g.lh - g.h)); return st.sy !== was; }

  // ---------- drawing ----------
  let told = '';
  // items(...): one display list entry; clip: around the field; hint, picked: the styles of ::placeholder and ::selection.
  function paint(el, out, {hint, picked, caretColor}) {
    const g = geometry(el); if (!g) return; const {st, k, l, x: cx} = scroll(el, g), {s, lh} = g, t = shown(el), focused = document.activeElement === el, [a, f] = selection(el), lo = Math.min(a, f), hi = Math.max(a, f), th = rest(s);
    const view = [g.x - CARET, many(el) ? g.b.y + g.b.bd[0] : g.b.y, g.w + 2 * CARET, many(el) ? g.b.h - g.b.bd[0] - g.b.bd[2] : g.b.h];
    if (!t && el.hasAttribute('placeholder')) { const p = el.getAttribute('placeholder').replace(NEWLINE, ' '), w = xs(p, s).at(-1), align = s['text-align'], free = Math.max(0, g.w - w); out.text(g.x + (align === 'center' ? free / 2 : align === 'right' || align === 'end' ? free : 0), g.top + (lh - th) / 2, p, w, hint.color, view); }
    g.lines.forEach((q, j) => {
      const y = g.top + j * lh - st.sy; if (y + lh <= view[1] || y >= view[1] + view[3]) return; const x0 = g.x + g.shift(q) - st.sx, at = i => x0 + xIn(q, i);
      // Only what shows: a long line would need a picture as wide as it is.
      let from = q.from, to = q.to; if (at(to) - at(from) > g.w) { while (from < to && at(from + 1) < view[0]) from++; while (to > from && at(to - 1) > view[0] + view[2]) to--; from = Math.max(q.from, charBreak(el, from + 1, -1)); to = Math.min(q.to, charBreak(el, to - 1, 1)); }
      const p = focused ? Math.max(from, Math.min(to, lo)) : to, r = focused ? Math.max(p, Math.min(to, hi)) : to;
      if (focused && lo !== hi && hi > q.from && lo <= q.to && r > p) out.fill(at(p), y, at(r) - at(p), lh, picked.background, view);
      for (const [i, e, c] of lo === hi || !focused || r === p ? [[from, to, s.color]] : [[from, p, s.color], [p, r, picked.color ?? s.color], [r, to, s.color]]) { const part = t.slice(i, e); if (part.trim()) out.text(at(i), y + (lh - th) / 2, part.replace(/\t/g, ' '), at(e) - at(i), c, view); }
      if (comp?.el === el) for (const [i, e, thick] of [[comp.a, comp.a + comp.n, 1], ...comp.target ? [[comp.a + comp.target[0], comp.a + comp.target[1], 2]] : []]) { const u = Math.max(i, q.from), v = Math.min(e, q.to); if (v > u) out.fill(at(u), y + (lh + th) / 2 - thick - 1, at(v) - at(u) - 1, thick, s.color, view); }
    });
    if (g.over) { const all = g.lines.length * g.lh, track = g.h, size = Math.max(20, track * g.h / all), bx = g.x + g.w + 4; out.fill(bx, g.y + (track - size) * st.sy / Math.max(1, all - g.h), 7, size, [138, 138, 138, 1], null, 3.5); }
    const y = g.top + k * lh - st.sy, x = g.x + cx - st.sx; st.caret = [x, y, lh];
    if (focused && windowOn && lo === hi && editable(el) && Math.floor((clock - since) / BLINK) % 2 === 0) out.fill(Math.min(x, g.x + g.w), y, CARET, lh, caretColor, view);
    if (focused) { const i = comp?.el === el ? comp.a + (comp.target?.[0] ?? 0) : f, j = lineAt(g.lines, i, false), q = g.lines[j]; st.at = [g.x + g.shift(q) + xIn(q, i) - st.sx, g.top + j * lh - st.sy, lh]; }
  }
  // After the frame: tells the window whether text is wanted, and where. map: a place in the field's space to the window's.
  function frame(map) {
    const el = active(), on = el && editable(el) && windowOn; let v = 'off';
    if (on) { const [x, y, h] = stateOf(el).at ?? [0, 0, 0], p = map(el, x, y), q = map(el, x, y + h); v = `${el.type === 'password' ? 'plain' : 'text'} ${Math.round(p[0])} ${Math.round(p[1])} ${Math.max(1, Math.round(q[1] - p[1]))}`; }
    if (v === told) return; told = v; if (on && !textInput) note('JS_TEXT_INPUT_UNSUPPORTED', 'text fields take no text from this window (built for Windows only)'); const [kind, x = 0, y = 0, h = 0] = v.split(' '); textInput?.(kind, +x, +y, +h);
  }

  document._valueSet = el => { const s = stateOf(el); s.undo.length = s.redo.length = 0; s.open = false; s.told = raw(el); s.reveal = true; if (comp?.el === el) { comp = null; deaf = true; textInput?.('cancel', 0, 0, 0); told = ''; } };
  document._selectionMoved = el => { const s = stateOf(el); s.open = false; s.goal = null; s.up = false; if (document.activeElement === el) awake(el); };
  document._leave = (el, windowOnly) => { if (windowOnly) windowOn = false; if (comp) settle(); if (isField(el)) change(el); };
  document._entered = el => { if (isField(el)) { const s = stateOf(el); s.told = raw(el); awake(el); } el._ring = keyboard || isField(el); };
  return {tick: t => { clock = t; }, key, text, compose, press, pull, settle: () => settle(true), drop: () => { const moved = !!drag?.moved; drag = null; return moved; }, dragging: () => !!drag, wheel, paint, frame, composing: () => !!comp, setKeyboard: v => { keyboard = v; }, setWindow: v => { windowOn = v; since = clock; },
    scrollTop: (el, v) => { const g = geometry(el), st = stateOf(el); if (v !== undefined) st.sy = Math.max(0, +v || 0); if (g) st.sy = Math.max(0, Math.min(st.sy, g.lines.length * g.lh - g.h)); return st.sy; }, scrollHeight: el => { const g = geometry(el); return g ? Math.max(g.h, g.lines.length * g.lh) + g.b.pd[0] + g.b.pd[2] : 0; }};
}
