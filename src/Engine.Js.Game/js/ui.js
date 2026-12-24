// Engine.Js.Game (J9a): the page's visible HTML, drawn by the engine UI over the WebGL2 canvas.
// A small CSS engine (the page's <style> sheets, style attributes and element.style), a layout of blocks, inline text,
// basic flex rows/columns and absolute/fixed boxes, and a display list the C# host draws with UiCanvas (rectangles,
// rounded corners, vertical/horizontal gradients and text cooked by the engine's UI font). Pointer events go to the
// element under the pointer (the canvas when no panel is there); buttons, range, checkbox and select get their
// default actions. What is outside this subset is named once in the page notes (JS_UI_*), never silently dropped.
// The list of what differs from a browser is in spec/js-backend-browser-surface-v1.md.
import {structuralPseudo} from './page.js';

const UA = `
html,body,div,p,h1,h2,h3,h4,h5,h6,nav,section,header,footer,main,article,aside,form,fieldset,figure,figcaption,
details,summary,address,blockquote,center,dl,dt,dd,hr,legend,menu,ul,ol,li,pre{display:block}
head,script,style,title,meta,link,template,option,optgroup,datalist,noscript,base{display:none}
[hidden]{display:none}
html{color:#000;font-size:16px}
body{margin:8px}
p{margin:1em 0}
h1{font-size:2em;font-weight:bold;margin:.67em 0}
h2{font-size:1.5em;font-weight:bold;margin:.83em 0}
h3{font-size:1.17em;font-weight:bold;margin:1em 0}
h4{font-weight:bold;margin:1.33em 0}
b,strong,th{font-weight:bold}
small{font-size:smaller}
a{color:#0000ee;cursor:pointer}
pre{white-space:pre;margin:1em 0}
ul,ol{margin:1em 0;padding-left:40px}
button,select{display:inline-block;font-size:13.333px;color:#000;border:1px solid #767676;border-radius:2px;background-color:#efefef;padding:1px 6px;text-align:center;white-space:nowrap}
select{background-color:#fff;padding:1px 2px 1px 4px;text-align:left}
input{display:inline-block;font-size:13.333px}
input[type=range]{width:129px;height:16px;margin:2px}
input[type=checkbox],input[type=radio]{width:13px;height:13px;margin:3px 3px 3px 4px}
label{cursor:default}
`;

const INHERITED = new Set(['color', 'font-size', 'font-weight', 'font-family', 'font-style', 'line-height', 'white-space', 'text-align',
  'visibility', 'pointer-events', 'letter-spacing', 'accent-color', 'cursor', 'text-transform', 'word-break', 'overflow-wrap']);
const SUPPORTED = new Set(['display', 'position', 'top', 'right', 'bottom', 'left', 'width', 'height', 'min-width', 'min-height', 'max-width',
  'max-height', 'margin-top', 'margin-right', 'margin-bottom', 'margin-left', 'padding-top', 'padding-right', 'padding-bottom', 'padding-left',
  'border-top-width', 'border-right-width', 'border-bottom-width', 'border-left-width', 'border-top-color', 'border-right-color',
  'border-bottom-color', 'border-left-color', 'border-top-style', 'border-right-style', 'border-bottom-style', 'border-left-style',
  'border-radius', 'background-color', 'background-image', 'color', 'font-size', 'font-weight', 'opacity', 'visibility', 'line-height',
  'white-space', 'text-align', 'box-sizing', 'flex-direction', 'flex-grow', 'flex-shrink', 'flex-basis', 'align-items', 'align-self',
  'justify-content', 'row-gap', 'column-gap', 'z-index', 'pointer-events', 'accent-color', 'overflow-x', 'overflow-y', 'flex-wrap',
  'font-style', 'text-transform']);
// No visible effect in this surface, by design (documented in the spec, no note): the engine UI font is used for every text.
const QUIET = new Set(['font-family', 'cursor', 'user-select', '-webkit-user-select', '-moz-user-select', '-ms-user-select', 'touch-action',
  'outline', 'outline-color', 'outline-style', 'outline-width', 'outline-offset', '-webkit-font-smoothing', '-moz-osx-font-smoothing',
  'appearance', '-webkit-appearance', '-moz-appearance', 'will-change', 'resize', 'scroll-behavior', '-webkit-tap-highlight-color',
  'caret-color', 'tab-size', '-webkit-text-size-adjust', 'text-size-adjust', 'text-rendering', 'font-variant-numeric', 'font-feature-settings',
  'overscroll-behavior', 'content-visibility', 'speak', 'list-style', 'list-style-type', 'word-break', 'overflow-wrap', 'word-wrap']);
const SIDES = ['top', 'right', 'bottom', 'left'];
const NAMED = {transparent: [0, 0, 0, 0], black: [0, 0, 0], white: [255, 255, 255], gray: [128, 128, 128], grey: [128, 128, 128],
  silver: [192, 192, 192], red: [255, 0, 0], maroon: [128, 0, 0], orange: [255, 165, 0], yellow: [255, 255, 0], olive: [128, 128, 0],
  lime: [0, 255, 0], green: [0, 128, 0], aqua: [0, 255, 255], cyan: [0, 255, 255], teal: [0, 128, 128], blue: [0, 0, 255], navy: [0, 0, 128],
  fuchsia: [255, 0, 255], magenta: [255, 0, 255], purple: [128, 0, 128], pink: [255, 192, 203], gold: [255, 215, 0], brown: [165, 42, 42],
  darkgray: [169, 169, 169], darkgrey: [169, 169, 169], lightgray: [211, 211, 211], lightgrey: [211, 211, 211], dimgray: [105, 105, 105],
  whitesmoke: [245, 245, 245], crimson: [220, 20, 60], coral: [255, 127, 80], salmon: [250, 128, 114], tomato: [255, 99, 71],
  skyblue: [135, 206, 235], steelblue: [70, 130, 180], royalblue: [65, 105, 225], dodgerblue: [30, 144, 255], deepskyblue: [0, 191, 255],
  limegreen: [50, 205, 50], forestgreen: [34, 139, 34], seagreen: [46, 139, 87], darkgreen: [0, 100, 0], indigo: [75, 0, 130],
  violet: [238, 130, 238], orchid: [218, 112, 214], khaki: [240, 230, 140], beige: [245, 245, 220], ivory: [255, 255, 240], tan: [210, 180, 140],
  chocolate: [210, 105, 30], sienna: [160, 82, 45], wheat: [245, 222, 179], lavender: [230, 230, 250], turquoise: [64, 224, 208],
  darkred: [139, 0, 0], darkblue: [0, 0, 139], lightblue: [173, 216, 230], lightgreen: [144, 238, 144], hotpink: [255, 105, 180],
  orangered: [255, 69, 0], greenyellow: [173, 255, 47], slategray: [112, 128, 144], darkslategray: [47, 79, 79], gainsboro: [220, 220, 220]};
const CJK = /[⺀-ヿ㐀-鿿豈-﫿＀-￯]/;
const WS = /[ \t\n\r\f]+/g;

export function installUi({document, win, measure, Element, Input, Select, reuse = true}) { // reuse: false works everything out in every frame (for checking)
  const notes = document._notes;
  const noted = new Set();
  const note = (code, what) => { const k = code + ': ' + what; if (!noted.has(k)) { noted.add(k); notes.add(k); } };

  // ---------- CSS ----------
  let order = 0;
  function parseSheet(text, origin) {
    const rules = [];
    text = text.replace(/\/\*[\s\S]*?\*\//g, '');
    let i = 0;
    const skipBlock = () => { let depth = 1; while (i < text.length && depth) { if (text[i] === '{') depth++; else if (text[i] === '}') depth--; i++; } };
    function block(media) {
      while (i < text.length) {
        while (i < text.length && /\s/.test(text[i])) i++;
        if (i >= text.length) return;
        if (text[i] === '}') { i++; return; }
        if (text[i] === '@') {
          const m = /^@([\w-]+)\s*([^{;]*)/.exec(text.slice(i)); i += m[0].length;
          if (text[i] === ';') { i++; if (m[1] !== 'charset') note('JS_UI_CSS_UNSUPPORTED', '@' + m[1]); continue; }
          i++;
          if (m[1] === 'media') block(media ? media + ' and ' + m[2].trim() : m[2].trim());
          else { note('JS_UI_CSS_UNSUPPORTED', '@' + m[1]); skipBlock(); }
          continue;
        }
        const open = text.indexOf('{', i); if (open < 0) return;
        const close = text.indexOf('}', open);
        const sel = text.slice(i, open).trim(), body = text.slice(open + 1, close < 0 ? text.length : close);
        i = close < 0 ? text.length : close + 1;
        const decls = parseDecls(body);
        for (const s of splitTop(sel)) {
          const c = compileSelector(s);
          if (c) rules.push({match: c.match, spec: c.spec, decls, origin, order: order++, media});
        }
      }
    }
    block(null);
    return rules;
  }
  function splitTop(s) {
    const out = []; let depth = 0, start = 0;
    for (let k = 0; k < s.length; k++) { const c = s[k]; if (c === '(' || c === '[') depth++; else if (c === ')' || c === ']') depth--; else if (c === ',' && !depth) { out.push(s.slice(start, k).trim()); start = k + 1; } }
    out.push(s.slice(start).trim());
    return out.filter(Boolean);
  }
  function parseDecls(body) {
    const out = [];
    for (const part of splitDecls(body)) {
      const c = part.indexOf(':'); if (c < 0) continue;
      const prop = part.slice(0, c).trim().toLowerCase(); let value = part.slice(c + 1).trim();
      if (!prop || !value) continue;
      const important = /!\s*important\s*$/i.test(value); if (important) value = value.replace(/!\s*important\s*$/i, '').trim();
      out.push({prop, value, important});
    }
    return out;
  }
  function splitDecls(body) {
    const out = []; let depth = 0, start = 0, quote = null;
    for (let k = 0; k < body.length; k++) {
      const c = body[k];
      if (quote) { if (c === quote) quote = null; continue; }
      if (c === '"' || c === "'") quote = c; else if (c === '(') depth++; else if (c === ')') depth--; else if (c === ';' && !depth) { out.push(body.slice(start, k)); start = k + 1; }
    }
    out.push(body.slice(start));
    return out;
  }
  // Compound selectors joined by descendant (space) and child (>) combinators.
  function compileSelector(s) {
    const tokens = s.replace(/\s*>\s*/g, ' > ').trim().split(/\s+/);
    const chain = [];
    let spec = [0, 0, 0];
    for (let k = 0; k < tokens.length; k++) {
      const t = tokens[k];
      if (t === '>') { chain.push('>'); continue; }
      if (t === '+' || t === '~') { note('JS_UI_SELECTOR_UNSUPPORTED', '"' + s + '" (sibling combinator ' + t + '; the rule is not applied)'); return null; }
      const c = compound(t, s); if (!c) return null;
      spec = spec.map((v, j) => v + c.spec[j]);
      chain.push(c.test);
    }
    const match = el => {
      let k = chain.length - 1;
      if (!chain[k](el)) return false;
      let node = el;
      for (k--; k >= 0; k--) {
        if (chain[k] === '>') { k--; node = node.parentElement; if (!node || !chain[k](node)) return false; continue; }
        const test = chain[k];
        for (node = node.parentElement; node && !test(node); node = node.parentElement);
        if (!node) return false;
      }
      return true;
    };
    return {match, spec};
  }
  function compound(t, whole) {
    const parts = t.match(/(::?[\w-]+(\([^)]*\))?|^[a-z][\w-]*|\*|#[\w-]+|\.[\w-]+|\[[^\]]+\])/gi) || [];
    if (parts.join('') !== t) { note('JS_UI_SELECTOR_UNSUPPORTED', '"' + whole + '" (the rule is not applied)'); return null; }
    const spec = [0, 0, 0], tests = [];
    for (const p of parts) {
      if (p === '*') continue;
      if (p.startsWith('::')) { note('JS_UI_SELECTOR_UNSUPPORTED', '"' + whole + '" (pseudo-element ' + p + '; the rule is not applied)'); return null; }
      if (p[0] === '#') { spec[0]++; tests.push(el => el.id === p.slice(1)); continue; }
      if (p[0] === '.') { spec[1]++; tests.push(el => el.classList.contains(p.slice(1))); continue; }
      if (p[0] === '[') {
        spec[1]++;
        const m = /^\[\s*([\w-]+)\s*(?:([~|^$*]?=)\s*("[^"]*"|'[^']*'|[^\]]*?))?\s*\]$/.exec(p);
        if (!m) { note('JS_UI_SELECTOR_UNSUPPORTED', '"' + whole + '"'); return null; }
        const name = m[1].toLowerCase(), op = m[2], v = m[3] === undefined ? null : m[3].replace(/^["']|["']$/g, '');
        tests.push(el => {
          const a = el.getAttribute(name); if (a === null) return false; if (!op) return true;
          const val = name === 'type' ? a.toLowerCase() : a;
          return op === '=' ? val === v : op === '~=' ? val.split(/\s+/).includes(v) : op === '^=' ? val.startsWith(v) : op === '$=' ? val.endsWith(v) : op === '*=' ? val.includes(v) : val === v || val.startsWith(v + '-');
        });
        continue;
      }
      if (p[0] === ':') {
        spec[1]++;
        const name = p.slice(1).replace(/\(.*$/, '').toLowerCase();
        const arg = (/\((.*)\)$/.exec(p) || [])[1];
        const t2 = pseudo(name, arg, whole); if (!t2) return null;
        tests.push(t2); continue;
      }
      spec[2]++; const tag = p.toLowerCase(); tests.push(el => el.localName === tag);
    }
    return {spec, test: el => tests.every(f => f(el))};
  }
  function pseudo(name, arg, whole) {
    switch (name) {
      case 'hover': return el => hover.has(el);
      case 'active': return el => active.has(el);
      case 'focus': case 'focus-visible': return el => document.activeElement === el;
      case 'focus-within': return el => { for (let n = document.activeElement; n; n = n.parentElement) if (n === el) return true; return false; };
      case 'checked': return el => !!el.checked;
      case 'disabled': return el => el.hasAttribute('disabled');
      case 'enabled': return el => !el.hasAttribute('disabled');
      case 'not': { const c = arg && compound(arg.trim(), whole); return c ? el => !c.test(el) : null; }
    }
    // J21b: :empty, :root, :first-child, :nth-child(an+b), ... as querySelector matches them (page.js).
    const t = structuralPseudo(name, arg);
    if (typeof t === 'function') return t;
    note('JS_UI_SELECTOR_UNSUPPORTED', '"' + whole + '" (:' + name + (arg !== undefined ? '(' + arg + ')' : '') + (t ? ': ' + t : '') + '; the rule is not applied)');
    return null;
  }
  function matchMedia(q) {
    const w = win.innerWidth, h = win.innerHeight;
    return q.split(',').some(alt => alt.split(/\band\b/i).every(part => {
      const s = part.trim().toLowerCase();
      if (!s || s === 'screen' || s === 'all' || s === 'only screen') return true;
      if (s === 'print') return false;
      const m = /^\(\s*(min|max)-(width|height)\s*:\s*([\d.]+)(px|em|rem)?\s*\)$/.exec(s);
      if (m) { const v = +m[3] * (m[4] === 'em' || m[4] === 'rem' ? 16 : 1), x = m[2] === 'width' ? w : h; return m[1] === 'min' ? x >= v : x <= v; }
      const o = /^\(\s*orientation\s*:\s*(landscape|portrait)\s*\)$/.exec(s); if (o) return (w >= h) === (o[1] === 'landscape');
      const c = /^\(\s*prefers-color-scheme\s*:\s*(light|dark)\s*\)$/.exec(s); if (c) return c[1] === 'light';
      note('JS_UI_CSS_UNSUPPORTED', '@media ' + s + ' (treated as not matching)'); return false;
    }));
  }
  if (!win.matchMedia) win.matchMedia = q => ({matches: matchMedia(q.replace(/^\s*\(?/, '(').replace(/\)?\s*$/, ')')), media: q, addEventListener() {}, removeEventListener() {}, addListener() {}, removeListener() {}});

  const uaRules = parseSheet(UA, 0);
  let sheetKey = null, pageRules = [];
  function rules() {
    const styles = document.getElementsByTagName('style'), key = styles.map(s => s.textContent).join('\u0000');
    if (key !== sheetKey) { sheetKey = key; pageRules = styles.flatMap(s => parseSheet(s.textContent, 1)); }
    for (const l of document.getElementsByTagName('link')) if ((l.getAttribute('rel') || '').toLowerCase() === 'stylesheet') note('JS_UI_CSS_UNSUPPORTED', '<link rel="stylesheet" href="' + l.getAttribute('href') + '"> (not loaded)');
    return [...uaRules, ...pageRules];
  }

  // ---------- computed style ----------
  const camel = p => p.replace(/-([a-z])/g, (m, c) => c.toUpperCase());
  const kebab = p => p.replace(/[A-Z]/g, c => '-' + c.toLowerCase());
  function inlineDecls(el) {
    const out = [];
    const attr = el.getAttribute('style'); if (attr) out.push(...parseDecls(attr));
    const st = el.style;
    if (st) for (const k of Object.keys(st)) {
      const v = st[k]; if (v === '' || v == null || typeof v === 'function') continue;
      if (k === 'cssText') { out.push(...parseDecls(String(v))); continue; }
      out.push({prop: k.startsWith('--') ? k : kebab(k), value: String(v), important: false});
    }
    return out;
  }
  function expand(prop, value, set) {
    const parts = splitValues(value);
    const box = (name, suffix = '') => { const [a, b = a, c = a, d = b] = parts; set(name + '-top' + suffix, a); set(name + '-right' + suffix, b); set(name + '-bottom' + suffix, c); set(name + '-left' + suffix, d); };
    switch (prop) {
      case 'margin': case 'padding': return box(prop);
      case 'inset': { const [a, b = a, c = a, d = b] = parts; set('top', a); set('right', b); set('bottom', c); set('left', d); return; }
      case 'border-width': return box('border', '-width');
      case 'border-color': return box('border', '-color');
      case 'border-style': return box('border', '-style');
      case 'border': case 'border-top': case 'border-right': case 'border-bottom': case 'border-left': {
        const sides = prop === 'border' ? SIDES : [prop.slice(7)];
        let w = 'medium', s = 'none', c = 'currentcolor';
        for (const p of parts) { if (/^(none|hidden|solid|dashed|dotted|double|groove|ridge|inset|outset)$/i.test(p)) s = p.toLowerCase(); else if (/^([\d.]+(px|em|rem)?|thin|medium|thick)$/i.test(p)) w = p; else c = p; }
        for (const side of sides) { set('border-' + side + '-width', w); set('border-' + side + '-style', s); set('border-' + side + '-color', c); }
        return;
      }
      case 'background': {
        if (value === 'none') { set('background-color', 'transparent'); set('background-image', 'none'); return; }
        const g = /(linear-gradient\(.*\)|url\(.*?\)|(?:radial|conic|repeating-[\w-]+)-gradient\(.*\))/i.exec(value);
        set('background-image', g ? g[1] : 'none');
        const rest = splitValues(g ? value.replace(g[1], '') : value).filter(p => !/^(no-repeat|repeat|repeat-x|repeat-y|center|top|left|right|bottom|fixed|scroll|cover|contain|\/|border-box|padding-box|content-box)$/i.test(p));
        set('background-color', rest.length ? rest[rest.length - 1] : 'transparent');
        return;
      }
      case 'font': {
        const m = /^(.*?)([\d.]+(?:px|em|rem|%|pt)|xx-small|x-small|small|medium|large|x-large|xx-large|smaller|larger)(?:\s*\/\s*([^\s]+))?\s+(.+)$/i.exec(value.trim());
        if (!m) { note('JS_UI_CSS_UNSUPPORTED', 'font: ' + value); return; }
        let weight = 'normal', style = 'normal';
        for (const p of m[1].trim().split(/\s+/).filter(Boolean)) { if (/^(bold|bolder|lighter|normal|\d00)$/i.test(p)) weight = p; if (/^(italic|oblique)$/i.test(p)) style = p; }
        set('font-style', style); set('font-weight', weight); set('font-size', m[2]); set('line-height', m[3] || 'normal'); set('font-family', m[4]);
        return;
      }
      case 'flex': {
        if (value === 'none') { set('flex-grow', '0'); set('flex-shrink', '0'); set('flex-basis', 'auto'); return; }
        if (value === 'auto') { set('flex-grow', '1'); set('flex-shrink', '1'); set('flex-basis', 'auto'); return; }
        const nums = parts.filter(p => /^[\d.]+$/.test(p)), basis = parts.find(p => !/^[\d.]+$/.test(p));
        set('flex-grow', nums[0] ?? '1'); set('flex-shrink', nums[1] ?? '1'); set('flex-basis', basis ?? '0%');
        return;
      }
      case 'flex-flow': for (const p of parts) set(/wrap/.test(p) ? 'flex-wrap' : 'flex-direction', p); return;
      case 'gap': set('row-gap', parts[0]); set('column-gap', parts[1] ?? parts[0]); return;
      case 'grid-gap': set('row-gap', parts[0]); set('column-gap', parts[1] ?? parts[0]); return;
      case 'overflow': set('overflow-x', parts[0]); set('overflow-y', parts[1] ?? parts[0]); return;
      case 'place-content': case 'place-items': note('JS_UI_CSS_UNSUPPORTED', prop + ' (grid alignment)'); return;
      default: set(prop, value);
    }
  }
  function splitValues(v) {
    const out = []; let depth = 0, cur = '';
    for (const c of v.trim()) { if (c === '(') depth++; if (c === ')') depth--; if (/\s/.test(c) && !depth) { if (cur) out.push(cur); cur = ''; } else cur += c; }
    if (cur) out.push(cur);
    return out;
  }
  const SHORT = new Set(['margin', 'padding', 'inset', 'border', 'border-top', 'border-right', 'border-bottom', 'border-left', 'border-width',
    'border-color', 'border-style', 'background', 'font', 'flex', 'flex-flow', 'gap', 'grid-gap', 'overflow', 'place-content', 'place-items']);

  // ---------- what changed since the last frame ----------
  // Everything a layout reads from the page: the tree, attributes, controls, pointer and focus states (these decide which rules
  // match), element.style and the texts. 0: nothing changed, 1: only element.style and texts (`restyled` has the elements), 2: more.
  let seen = [], seenTexts = [], seenInline = new Map(), restyled = new Set();
  function changes() {
    const now = [win.innerWidth, win.innerHeight, win.devicePixelRatio, document.activeElement], texts = [], inline = new Map();
    let level = 0; restyled = new Set();
    const visit = el => {
      const nodes = el.childNodes, st = el.style;
      now.push(el, nodes.length, hover.has(el), active.has(el), el._checked, el._value, el._selected, el._kind);
      for (const [k, v] of el._attrs) now.push(k, v);
      if (st) {
        const was = seenInline.get(el), mine = [];
        for (const k of Object.keys(st)) mine.push(k, st[k]);
        inline.set(el, mine);
        if (!was || was.length !== mine.length || mine.some((v, i) => v !== was[i])) { restyled.add(el); level = 1; }
      }
      for (const n of nodes) {
        if (n.nodeType === 3) { now.push(n, n.data === '', el.localName === 'style' ? n.data : null); texts.push(n.data); } // :empty asks for the second; a <style>'s text is rules
        else if (n.nodeType === 1) visit(n);
      }
    };
    visit(document.documentElement);
    const differs = (a, b) => { if (a.length !== b.length) return true; for (let i = 0; i < a.length; i++) if (a[i] !== b[i]) return true; return false; };
    if (texts.length !== seenTexts.length || differs(texts, seenTexts)) level = 1;
    if (differs(now, seen)) level = 2;
    seen = now; seenTexts = texts; seenInline = inline;
    return level;
  }

  // kept: the styles of the last frame when the same rules match as then. An element whose own and parent's style is as before keeps its style.
  function computeStyles(allRules, kept) {
    const styles = new Map();
    const active = allRules.filter(r => !r.media || matchMedia(r.media));
    const root = {color: [0, 0, 0, 1], 'font-size': 16, 'font-weight': 400, 'line-height': 'normal', 'white-space': 'normal', 'text-align': 'start',
      visibility: 'visible', 'pointer-events': 'auto', 'letter-spacing': 'normal', 'accent-color': 'auto', vars: {}, 'font-style': 'normal', 'text-transform': 'none'};
    const visit = (el, parent) => {
      const old = kept && !restyled.has(el) ? kept.get(el) : null;
      if (old && (el === document.documentElement || kept.get(el.parentNode) === parent)) { styles.set(el, old); for (const c of el.children) visit(c, old); return; }
      const decls = [];
      for (const r of active) if (r.match(el)) for (const d of r.decls) decls.push({d, imp: d.important ? 1 : 0, origin: r.origin, spec: r.spec, order: r.order});
      let k = 1e9; for (const d of inlineDecls(el)) decls.push({d, imp: d.important ? 1 : 0, origin: 2, spec: [0, 0, 0], order: k++});
      decls.sort((a, b) => a.imp - b.imp || (a.imp ? b.origin - a.origin : a.origin - b.origin) || a.spec[0] - b.spec[0] || a.spec[1] - b.spec[1] || a.spec[2] - b.spec[2] || a.order - b.order);
      const spec = {}, vars = {...parent.vars};
      for (const {d} of decls) if (d.prop.startsWith('--')) vars[d.prop] = d.value;
      for (const {d} of decls) {
        if (d.prop.startsWith('--')) continue;
        let value = d.value;
        if (value.includes('var(')) { value = substitute(value, vars); if (value == null) { note('JS_UI_CSS_UNSUPPORTED', d.prop + ': ' + d.value + ' (an undefined var())'); continue; } }
        const set = (p, v) => { spec[p] = v; };
        if (SHORT.has(d.prop)) expand(d.prop, value, set); else set(d.prop, value);
      }
      const s = {el, vars};
      for (const p of INHERITED) s[p] = parent[p];
      s.display = 'inline';
      for (const [p, v0] of Object.entries(spec)) {
        let v = v0.trim();
        if (v === 'inherit') { s[p] = parent[p]; continue; }
        if (v === 'initial' || v === 'unset' || v === 'revert') { if (INHERITED.has(p) && v !== 'initial') s[p] = parent[p]; else delete s[p]; if (p === 'display') s.display = 'inline'; continue; }
        if (!SUPPORTED.has(p)) { if (!QUIET.has(p) && !p.startsWith('-webkit-scrollbar')) note('JS_UI_CSS_UNSUPPORTED', p + (p === 'transition' || p === 'animation' ? ' (values change at once)' : '')); continue; }
        s[p] = v;
      }
      // Resolved here: font size (others resolve against their containing block during layout).
      s['font-size'] = fontSize(spec['font-size'] && spec['font-size'] !== 'inherit' ? spec['font-size'] : null, parent['font-size']);
      if (typeof s.color === 'string') s.color = color(s.color, parent.color) || parent.color;
      s['font-weight'] = weight(s['font-weight'], parent['font-weight']);
      if (el.hidden) s.display = 'none';
      if (typeof s['letter-spacing'] === 'string' && s['letter-spacing'] !== 'normal' && parseFloat(s['letter-spacing']) !== 0) note('JS_UI_CSS_UNSUPPORTED', 'letter-spacing (text is drawn without the extra spacing)');
      if (s['font-style'] && s['font-style'] !== 'normal') note('JS_UI_CSS_UNSUPPORTED', 'font-style: ' + s['font-style'] + ' (drawn upright)');
      styles.set(el, s);
      for (const c of el.children) visit(c, s);
    };
    visit(document.documentElement, root);
    return styles;
  }
  function substitute(value, vars) {
    let guard = 0;
    while (value.includes('var(') && guard++ < 16) {
      const m = /var\(\s*(--[\w-]+)\s*(?:,\s*([^()]*(?:\([^()]*\))?[^()]*))?\)/.exec(value); if (!m) return null;
      const v = vars[m[1]] ?? m[2]; if (v == null) return null;
      value = value.replace(m[0], v.trim());
    }
    return value;
  }
  function fontSize(v, parent) {
    if (v == null) return parent;
    const k = {'xx-small': 9, 'x-small': 10, small: 13, medium: 16, large: 18, 'x-large': 24, 'xx-large': 32, smaller: parent / 1.2, larger: parent * 1.2}[v];
    if (k) return k;
    const n = len(v, parent, parent); return n == null ? parent : n;
  }
  function weight(v, parent) {
    if (typeof v === 'number') return v;
    if (v == null || v === 'normal') return v == null ? parent : 400;
    if (v === 'bold') return 700; if (v === 'bolder') return Math.min(900, parent + 300); if (v === 'lighter') return Math.max(100, parent - 300);
    const n = parseInt(v); return n >= 100 && n <= 900 ? n : parent;
  }
  // A length in CSS pixels, null for auto / unknown. base: what % refers to.
  function len(v, base, fs) {
    if (v == null || v === 'auto' || v === 'none' || v === '') return null;
    if (typeof v === 'number') return v;
    const m = /^(-?[\d.]+)(px|%|em|rem|vw|vh|vmin|vmax|pt|ch|ex)?$/.exec(v.trim());
    if (!m) {
      if (/^calc\(/.test(v)) return calc(v, base, fs);
      if (v === 'thin') return 1; if (v === 'medium') return 3; if (v === 'thick') return 5;
      note('JS_UI_CSS_UNSUPPORTED', 'the length ' + v); return null;
    }
    const n = +m[1];
    switch (m[2]) {
      case '%': return base == null ? null : n * base / 100;
      case 'em': return n * fs; case 'rem': return n * 16; case 'pt': return n * 4 / 3; case 'ch': case 'ex': return n * fs / 2;
      case 'vw': return n * win.innerWidth / 100; case 'vh': return n * win.innerHeight / 100;
      case 'vmin': return n * Math.min(win.innerWidth, win.innerHeight) / 100; case 'vmax': return n * Math.max(win.innerWidth, win.innerHeight) / 100;
      default: return n;
    }
  }
  // calc() with + - * / over lengths (no nesting beyond parentheses of the same kind).
  function calc(v, base, fs) {
    const expr = v.replace(/^calc/, '').replace(/(-?[\d.]+)(px|%|em|rem|vw|vh|vmin|vmax|pt)?/g, (m) => { const x = len(m, base, fs); return x == null ? 'NaN' : String(x); });
    if (!/^[\d\s.+\-*/()eNa]+$/.test(expr)) { note('JS_UI_CSS_UNSUPPORTED', 'the length ' + v); return null; }
    try { const r = Function('return ' + expr)(); return Number.isFinite(r) ? r : null; } catch { return null; }
  }
  function color(v, current) {
    if (v == null) return null;
    if (Array.isArray(v)) return v;
    v = v.trim().toLowerCase();
    if (v === 'currentcolor') return current;
    if (NAMED[v]) { const c = NAMED[v]; return c.length === 4 ? c : [...c, 1]; }
    let m = /^#([0-9a-f]{3,8})$/.exec(v);
    if (m) {
      let h = m[1]; if (h.length === 3 || h.length === 4) h = [...h].map(c => c + c).join('');
      if (h.length !== 6 && h.length !== 8) return null;
      return [parseInt(h.slice(0, 2), 16), parseInt(h.slice(2, 4), 16), parseInt(h.slice(4, 6), 16), h.length === 8 ? parseInt(h.slice(6, 8), 16) / 255 : 1];
    }
    m = /^(rgba?|hsla?)\((.*)\)$/.exec(v);
    if (m) {
      const p = m[2].split(/[\s,/]+/).filter(Boolean);
      const a = p[3] == null ? 1 : p[3].endsWith('%') ? parseFloat(p[3]) / 100 : +p[3];
      if (m[1].startsWith('rgb')) return [...p.slice(0, 3).map(x => x.endsWith('%') ? parseFloat(x) * 2.55 : +x), a];
      const h = parseFloat(p[0]) / 360, s = parseFloat(p[1]) / 100, l = parseFloat(p[2]) / 100;
      const f = n => { const k = (n + h * 12) % 12, aa = s * Math.min(l, 1 - l); return 255 * (l - aa * Math.max(-1, Math.min(k - 3, 9 - k, 1))); };
      return [f(0), f(8), f(4), a];
    }
    note('JS_UI_CSS_UNSUPPORTED', 'the color ' + v); return null;
  }
  // linear-gradient(...) as stops [t, r, g, b, a] along a vertical or horizontal axis.
  function gradient(v, current) {
    const m = /^linear-gradient\((.*)\)$/i.exec(v.trim());
    if (!m) { note('JS_UI_CSS_UNSUPPORTED', 'background-image: ' + v.slice(0, 40) + ' (not drawn)'); return null; }
    const args = splitTop(m[1]);
    let dir = 'to bottom';
    if (/^(to\s|[-\d.]+deg)/.test(args[0])) dir = args.shift().trim();
    const axis = {'to bottom': ['v', false], '180deg': ['v', false], 'to top': ['v', true], '0deg': ['v', true], 'to right': ['h', false], '90deg': ['h', false], 'to left': ['h', true], '270deg': ['h', true]}[dir];
    if (!axis) { note('JS_UI_CSS_UNSUPPORTED', 'linear-gradient direction ' + dir + ' (drawn top to bottom)'); }
    const stops = args.map(a => { const p = splitValues(a); return {c: color(p[0], current), at: p[1] && p[1].endsWith('%') ? parseFloat(p[1]) / 100 : null}; });
    if (stops.some(s => !s.c) || stops.length < 2) return null;
    stops.forEach((s, i) => { if (s.at == null) s.at = i === 0 ? 0 : i === stops.length - 1 ? 1 : null; });
    for (let i = 1; i < stops.length - 1; i++) if (stops[i].at == null) { let j = i; while (stops[j].at == null) j++; const a = stops[i - 1].at, b = stops[j].at; for (let k = i; k < j; k++) stops[k].at = a + (b - a) * (k - i + 1) / (j - i + 1); }
    let out = stops.map(s => [s.at, ...s.c]);
    if (axis && axis[1]) out = out.reverse().map(s => [1 - s[0], ...s.slice(1)]);
    return {dir: axis ? axis[0] : 'v', stops: out};
  }

  // ---------- text ----------
  const measured = new Map();
  function textSize(t, px, w) {
    const key = w + '|' + px + '|' + t;
    let r = measured.get(key);
    if (!r) {
      if (measured.size > 20000) measured.clear();
      const dpr = win.devicePixelRatio || 1;
      const [mw, mh] = measure(t, Math.min(256, Math.max(1, px * dpr)), w).split(',').map(Number);
      r = [mw / dpr, mh / dpr]; measured.set(key, r);
    }
    return r;
  }
  const spaceWidth = (px, w) => Math.max(0, textSize('x x', px, w)[0] - textSize('xx', px, w)[0]);
  const lineHeightOf = s => {
    const v = s['line-height'];
    if (v == null || v === 'normal') return textSize('Xg', s['font-size'], s['font-weight'])[1];
    if (/^[\d.]+$/.test(v)) return +v * s['font-size'];
    return len(v, s['font-size'], s['font-size']) ?? textSize('Xg', s['font-size'], s['font-weight'])[1];
  };
  const transform = (t, s) => s['text-transform'] === 'uppercase' ? t.toUpperCase() : s['text-transform'] === 'lowercase' ? t.toLowerCase() : t;

  // ---------- boxes ----------
  const REPLACED = new Set(['input', 'select', 'canvas', 'img', 'svg', 'video', 'textarea', 'iframe']);
  function build(el, styles, parent) {
    const s = styles.get(el);
    if (!s || s.display === 'none') return null;
    const tag = el.localName;
    if (['img', 'svg', 'video', 'iframe', 'table', 'textarea'].includes(tag)) note('JS_UI_ELEMENT_UNSUPPORTED', '<' + tag + '> (' + (tag === 'table' ? 'laid out as blocks' : 'not drawn') + ')');
    if (tag === 'input' && !['range', 'checkbox', 'button', 'submit', 'radio'].includes(el.type)) note('JS_UI_ELEMENT_UNSUPPORTED', '<input type=' + el.type + '> (drawn as a box with its value; not editable)');
    if (tag === 'canvas' && el._kind === '2d') note('JS_UI_ELEMENT_UNSUPPORTED', 'a visible 2D <canvas> (not drawn; use it as a texture)');
    const pos = s.position || 'static';
    let display = s.display;
    if (display === 'grid' || display === 'inline-grid' || display === 'table' || display === 'table-row' || display === 'table-cell' || display === 'list-item') {
      if (display !== 'list-item') note('JS_UI_CSS_UNSUPPORTED', 'display: ' + display + ' (laid out as a block)');
      display = display.startsWith('inline') ? 'inline-block' : 'block';
    }
    if (s.float && s.float !== 'none') note('JS_UI_CSS_UNSUPPORTED', 'float');
    if (pos === 'absolute' || pos === 'fixed') display = display === 'inline-flex' ? 'flex' : display === 'flex' ? 'flex' : 'block';
    else if (parent && (parent.display === 'flex')) display = display === 'inline-flex' || display === 'flex' ? 'flex' : 'block';
    if (pos === 'sticky') note('JS_UI_CSS_UNSUPPORTED', 'position: sticky (laid out as relative)');
    const box = {el, s, display, pos: pos === 'sticky' ? 'relative' : pos, children: [], tag, replaced: REPLACED.has(tag) || tag === 'button' && false};
    if (box.replaced) return box;
    const ws = s['white-space'];
    for (const n of el.childNodes) {
      if (n.nodeType === 3) { if (n.data) box.children.push({text: n.data, s, parent: box}); continue; }
      if (n.nodeType !== 1) continue;
      if (n.localName === 'br') { box.children.push({br: true, s, parent: box}); continue; }
      const c = build(n, styles, box); if (!c) continue;
      if (c.display === 'contents') { box.children.push(...c.children); continue; }
      box.children.push(c);
    }
    box.ws = ws;
    return box;
  }
  const inFlow = b => !b.text && !b.br && (b.pos === 'absolute' || b.pos === 'fixed') ? false : true;
  const isInline = b => b.text != null || b.br || b.display === 'inline' || b.display === 'inline-block' || b.display === 'inline-flex' || (b.replaced && b.display !== 'block');
  const sides = (s, name, suffix, base) => SIDES.map(side => len(s[name + '-' + side + suffix], base, s['font-size']) ?? 0);
  function edges(b, cbW) {
    const s = b.s;
    b.m = sides(s, 'margin', '', cbW);
    b.mAuto = SIDES.map(side => s['margin-' + side] === 'auto');
    b.pd = sides(s, 'padding', '', cbW);
    b.bd = SIDES.map(side => { const st = s['border-' + side + '-style']; return !st || st === 'none' || st === 'hidden' ? 0 : len(s['border-' + side + '-width'] ?? 'medium', null, s['font-size']) ?? 0; });
  }
  const hpb = b => b.pd[1] + b.pd[3] + b.bd[1] + b.bd[3];
  const vpb = b => b.pd[0] + b.pd[2] + b.bd[0] + b.bd[2];
  // A width/height declaration as a border-box size, or null.
  function declared(b, prop, base) {
    const v = len(b.s[prop], base, b.s['font-size']); if (v == null) return null;
    return b.s['box-sizing'] === 'border-box' ? v : v + (prop.includes('width') ? hpb(b) : vpb(b));
  }
  function clampW(b, w, base) {
    const mx = declared(b, 'max-width', base), mn = declared(b, 'min-width', base);
    if (mx != null) w = Math.min(w, mx); if (mn != null) w = Math.max(w, mn); return w;
  }
  function clampH(b, h, base) {
    const mx = declared(b, 'max-height', base), mn = declared(b, 'min-height', base);
    if (mx != null) h = Math.min(h, mx); if (mn != null) h = Math.max(h, mn); return h;
  }
  // Intrinsic size of replaced elements and controls (border box).
  function intrinsic(b) {
    const el = b.el, s = b.s;
    if (b.tag === 'canvas') return [el.clientWidth, el.clientHeight];
    if (b.tag === 'select') {
      let w = 0; for (const o of el.options) w = Math.max(w, textSize(o.text || ' ', s['font-size'], s['font-weight'])[0]);
      return [w + 20 + hpb(b), lineHeightOf(s) + vpb(b)];
    }
    if (b.tag === 'input') {
      if (el.type === 'range') return [129, 16]; if (el.type === 'checkbox' || el.type === 'radio') return [13, 13];
      if (el.type === 'button' || el.type === 'submit') return [textSize(el.value || ' ', s['font-size'], s['font-weight'])[0] + 12 + 4, lineHeightOf(s) + 4];
      return [153, lineHeightOf(s) + 6];
    }
    const w = +el.getAttribute('width') || 0, h = +el.getAttribute('height') || 0;
    return [w, h];
  }

  // Inline content: atoms (words, spaces, boxes, breaks) placed on lines.
  function atomsOf(items, out, owners) {
    for (const it of items) {
      if (it.br) { out.push({br: true, s: it.s, owners}); continue; }
      if (it.text != null) {
        const s = it.s, ws = s['white-space'] || 'normal';
        let t = transform(it.text, s);
        const keepSpaces = ws === 'pre' || ws === 'pre-wrap' || ws === 'break-spaces', keepLines = keepSpaces || ws === 'pre-line';
        const wrap = !(ws === 'nowrap' || ws === 'pre');
        const lines = keepLines ? t.split('\n') : [t.replace(/\n/g, ' ')];
        lines.forEach((line, li) => {
          if (li) out.push({br: true, s, owners});
          if (!keepSpaces) line = line.replace(/[ \t\r\f]+/g, ' ');
          for (const tok of line.match(/ +|[⺀-ヿ㐀-鿿豈-﫿＀-￯]|[^ ⺀-ヿ㐀-鿿豈-﫿＀-￯]+/g) || []) {
            if (tok[0] === ' ') out.push({space: tok.length, s, owners, wrap, keep: keepSpaces});
            else out.push({word: tok, s, owners, wrap: wrap, cjk: CJK.test(tok)});
          }
        });
        continue;
      }
      if (it.display === 'inline' && !it.replaced) {
        edges(it, 0);
        const o = [...owners, it];
        out.push({open: it, s: it.s, owners: o, w: it.m[3] + it.bd[3] + it.pd[3]});
        atomsOf(it.children.filter(inFlow), out, o);
        out.push({close: it, s: it.s, owners: o, w: it.m[1] + it.bd[1] + it.pd[1]});
        for (const c of it.children) if (!inFlow(c)) absolutes.push(c);
        continue;
      }
      out.push({box: it, s: it.s, owners});
    }
    return out;
  }
  let absolutes = [];
  // Lays out inline atoms at (x, y) in width w; returns the height. measureOnly: the widest line without wrapping.
  function layoutInline(items, x, y, w, container, measureOnly) {
    const atoms = atomsOf(items, [], []);
    const lines = []; let line = {atoms: [], w: 0}; lines.push(line);
    const widthOf = a => {
      if (a.word) return textSize(a.word, a.s['font-size'], a.s['font-weight'])[0];
      if (a.space) return a.keep ? a.space * spaceWidth(a.s['font-size'], a.s['font-weight']) : spaceWidth(a.s['font-size'], a.s['font-weight']);
      if (a.box) { if (a.bw == null) sizeAtomic(a.box, w); return a.box.mw; }
      return a.w || 0;
    };
    for (const a of atoms) {
      if (a.br) { line.br = a; line = {atoms: [], w: 0}; lines.push(line); continue; }
      if (a.space && !a.keep && (!line.atoms.length || line.atoms[line.atoms.length - 1].space)) continue;
      a.aw = widthOf(a);
      const breakable = a.word ? a.wrap : a.box ? a.s['white-space'] !== 'nowrap' : false;
      if (!measureOnly && breakable && line.atoms.length && line.w + a.aw > w + 0.01) {
        while (line.atoms.length && line.atoms[line.atoms.length - 1].space && !line.atoms[line.atoms.length - 1].keep) line.w -= line.atoms.pop().aw;
        line = {atoms: [], w: 0}; lines.push(line);
        if (a.space && !a.keep) continue;
      }
      line.atoms.push(a); line.w += a.aw;
    }
    for (const l of lines) while (l.atoms.length && l.atoms[l.atoms.length - 1].space && !l.atoms[l.atoms.length - 1].keep) l.w -= l.atoms.pop().aw;
    if (measureOnly) return Math.max(0, ...lines.map(l => l.w));
    let cy = y;
    const align = container.s['text-align'];
    for (const l of lines) {
      if (!l.atoms.length && !l.br) continue;
      let lh = 0;
      for (const a of l.atoms) lh = Math.max(lh, a.box ? a.box.mh : lineHeightOf(a.s));
      if (!l.atoms.length) lh = lineHeightOf(l.br.s);
      let cx = x + (align === 'center' ? (w - l.w) / 2 : align === 'right' || align === 'end' ? w - l.w : 0);
      for (const a of l.atoms) {
        if (a.box) {
          const bx = cx + a.box.m[3], by = cy + (lh - a.box.mh) / 2 + a.box.m[0];
          placeAtomic(a.box, bx, by);
        } else if (a.word || a.space) {
          const th = textSize('Xg', a.s['font-size'], a.s['font-weight'])[1];
          a.x = cx; a.y = cy + (lh - th) / 2; a.h = th;
          if (a.word) runs.push({owner: a.owners[a.owners.length - 1] || container, s: a.s, x: a.x, y: a.y, w: a.aw, h: th, text: a.word, line: l});
          else runs.push({owner: a.owners[a.owners.length - 1] || container, s: a.s, x: a.x, y: a.y, w: a.aw, h: th, text: ' ', line: l, space: true});
        }
        for (const o of a.owners) { const f = (o.frags ??= new Map()); let r = f.get(l); if (!r) { r = {x0: Infinity, x1: -Infinity, y0: cy, y1: cy + lh}; f.set(l, r); fragLog.push([o, l]); } r.x0 = Math.min(r.x0, cx); r.x1 = Math.max(r.x1, cx + a.aw); }
        cx += a.aw;
      }
      cy += lh;
    }
    return cy - y;
  }
  let runs = [], fragLog = [];
  // Width of an atomic inline (inline-block, replaced) from its content: margin-box width in a.box.mw.
  function sizeAtomic(b, avail) {
    edges(b, avail);
    let w = declared(b, 'width', avail);
    if (w == null) w = b.replaced ? intrinsic(b)[0] : Math.min(maxContent(b), Math.max(0, avail - b.m[1] - b.m[3]));
    w = clampW(b, w, avail);
    b.w = w; b.mw = w + b.m[1] + b.m[3];
    let h = declared(b, 'height', null);
    if (h == null) h = b.replaced ? intrinsic(b)[1] : contentHeight(b, w);
    b.h = clampH(b, h, null); b.mh = b.h + b.m[0] + b.m[2];
  }
  function contentHeight(b, w) {
    const save = runs.length, saveAbs = absolutes.length, saveFrags = fragLog.length;
    const h = layoutContent(b, 0, 0, w - hpb(b), true);
    runs.length = save; absolutes.length = saveAbs;
    for (const [o, l] of fragLog.splice(saveFrags)) o.frags.delete(l);
    return h + vpb(b);
  }
  function placeAtomic(b, x, y) {
    b.x = x; b.y = y;
    if (!b.replaced) { const h = layoutContent(b, x + b.bd[3] + b.pd[3], y + b.bd[0] + b.pd[0], b.w - hpb(b)); if (b.s.height == null || b.s.height === 'auto') b.h = clampH(b, h + vpb(b), null); }
    placed.set(b.el, b);
  }
  let placed = new Map();
  // max-content width (border box) of a box.
  function maxContent(b) {
    if (b.text != null) return layoutInline([b], 0, 0, Infinity, {s: b.s}, true);
    edges(b, 0);
    const d = declared(b, 'width', null); if (d != null) return d;
    if (b.replaced) return intrinsic(b)[0];
    const kids = b.children.filter(inFlow);
    let w = 0;
    if (b.display === 'flex') {
      const row = !(b.s['flex-direction'] || 'row').startsWith('column');
      const gap = len(b.s['column-gap'], 0, b.s['font-size']) ?? 0;
      const items = flexItems(b);
      for (const it of items) { const iw = maxContent(it) + (it.m ? it.m[1] + it.m[3] : 0); w = row ? w + iw : Math.max(w, iw); }
      if (row && items.length > 1) w += gap * (items.length - 1);
    } else {
      let run = [];
      const flush = () => { if (run.length) w = Math.max(w, layoutInline(run, 0, 0, Infinity, b, true)); run = []; };
      for (const c of kids) { if (isInline(c)) run.push(c); else { flush(); edges(c, 0); w = Math.max(w, maxContent(c) + c.m[1] + c.m[3]); } }
      flush();
    }
    return w + hpb(b);
  }
  function flexItems(b) {
    const out = []; let run = [];
    const flush = () => { if (run.some(r => r.text == null || r.text.trim())) out.push({anon: true, el: b.el, s: {...b.s, display: 'block', width: null, height: null, 'min-width': null, 'max-width': null, margin: null,
      ...Object.fromEntries(['margin', 'padding'].flatMap(p => SIDES.map(sd => [p + '-' + sd, '0']))), 'border-top-style': 'none', 'border-right-style': 'none', 'border-bottom-style': 'none', 'border-left-style': 'none',
      'background-color': null, 'background-image': null, 'flex-grow': '0', 'flex-shrink': '1', 'flex-basis': 'auto', opacity: null, position: 'static'}, display: 'block', pos: 'static', children: run, tag: '#anon'}); run = []; };
    for (const c of b.children) {
      if (!inFlow(c)) continue;
      if (c.text != null || c.br) { run.push(c); continue; }
      flush(); out.push(c);
    }
    flush();
    return out;
  }
  // Lays out a box's content at the content-box origin (x, y) with content width w; returns the content height.
  function layoutContent(b, x, y, w, measureOnly) {
    if (b.replaced) return 0;
    if (b.display === 'flex') return layoutFlex(b, x, y, w, measureOnly);
    let cy = y, run = [], prevMargin = 0;
    const flush = () => {
      if (!run.length) return;
      if (run.some(r => !(r.text != null && !r.text.trim() && (b.ws || 'normal') !== 'pre'))) { cy += prevMargin; prevMargin = 0; cy += layoutInline(run, x, cy, w, b); }
      run = [];
    };
    for (const c of b.children) {
      if (!inFlow(c)) { c.staticPos = [x, cy + (run.length ? 0 : prevMargin)]; absolutes.push(c); continue; }
      if (isInline(c)) { run.push(c); continue; }
      flush();
      edges(c, w);
      const collapse = Math.max(prevMargin, c.m[0]);
      layoutBlock(c, x, cy + collapse - c.m[0], w);
      cy += collapse - c.m[0] + c.m[0] + c.h; prevMargin = c.m[2];
    }
    flush();
    return cy + prevMargin - y;
  }
  // A block-level box at margin-box origin (x, y) in available width w.
  function layoutBlock(b, x, y, w, forcedW, forcedH) {
    edges(b, w);
    let bw = forcedW ?? declared(b, 'width', w);
    const autoW = bw == null;
    if (autoW) bw = w - b.m[1] - b.m[3];
    bw = clampW(b, bw, w);
    let mx = b.m[3];
    if (!autoW && forcedW == null) {
      const free = w - bw - b.m[1] - b.m[3];
      if (b.mAuto[1] && b.mAuto[3]) mx = (w - bw) / 2; else if (b.mAuto[3]) mx = w - bw - b.m[1];
      void free;
    }
    b.x = x + mx; b.y = y + b.m[0]; b.w = bw;
    const ch = b.replaced ? intrinsic(b)[1] - vpb(b) : layoutContent(b, b.x + b.bd[3] + b.pd[3], b.y + b.bd[0] + b.pd[0], bw - hpb(b));
    let bh = forcedH ?? declared(b, 'height', null);
    if (bh == null) bh = ch + vpb(b);
    b.h = clampH(b, bh, null);
    if (!b.anon) placed.set(b.el, b);
    return b;
  }
  function layoutFlex(b, x, y, w, measureOnly) {
    const s = b.s, row = !(s['flex-direction'] || 'row').startsWith('column'), reverse = (s['flex-direction'] || '').endsWith('reverse');
    if (s['flex-wrap'] && s['flex-wrap'] !== 'nowrap') note('JS_UI_CSS_UNSUPPORTED', 'flex-wrap: ' + s['flex-wrap'] + ' (one line)');
    const gap = len(row ? s['column-gap'] : s['row-gap'], w, s['font-size']) ?? 0;
    let items = flexItems(b);
    for (const c of b.children) if (!inFlow(c)) { c.staticPos = [x, y]; absolutes.push(c); }
    if (reverse) items = items.reverse();
    if (!measureOnly) b.anons = items.filter(i => i.anon);
    const definiteH = declared(b, 'height', null);
    const mainSize = row ? w : (definiteH != null ? definiteH - vpb(b) : null);
    for (const it of items) {
      edges(it, w);
      const basis = it.s['flex-basis'];
      let base = basis && basis !== 'auto' && basis !== 'content' ? (len(basis, mainSize, it.s['font-size']) ?? 0) + (row ? hpb(it) : vpb(it)) : null;
      if (base == null) base = row ? (declared(it, 'width', w) ?? (it.replaced ? intrinsic(it)[0] : maxContent(it))) : (declared(it, 'height', null) ?? (it.replaced ? intrinsic(it)[1] : contentHeight(it, crossWidth(it, w))));
      it.base = base; it.grow = +(it.s['flex-grow'] ?? 0) || 0; it.shrink = it.s['flex-shrink'] == null ? 1 : +it.s['flex-shrink'];
      it.minMain = row ? (declared(it, 'min-width', w) ?? (it.s['min-width'] == null || it.s['min-width'] === 'auto' ? minContent(it) : 0)) : (declared(it, 'min-height', null) ?? 0);
      it.mainM = row ? it.m[1] + it.m[3] : it.m[0] + it.m[2];
    }
    let used = items.reduce((a, it) => a + it.base + it.mainM, 0) + gap * Math.max(0, items.length - 1);
    let main = mainSize ?? used;
    let free = main - used;
    if (free > 0) { const g = items.reduce((a, it) => a + it.grow, 0); if (g > 0) for (const it of items) it.base += free * it.grow / g; free = g > 0 ? 0 : free; }
    else if (free < 0) {
      const sw = items.reduce((a, it) => a + it.shrink * it.base, 0);
      if (sw > 0) for (const it of items) it.base = Math.max(it.minMain, it.base + free * it.shrink * it.base / sw);
      free = main - items.reduce((a, it) => a + it.base + it.mainM, 0) - gap * Math.max(0, items.length - 1);
    }
    const autoM = items.reduce((a, it) => a + (row ? (it.mAuto[1] ? 1 : 0) + (it.mAuto[3] ? 1 : 0) : (it.mAuto[0] ? 1 : 0) + (it.mAuto[2] ? 1 : 0)), 0);
    // Cross sizes.
    for (const it of items) {
      if (row) { it.w = it.base; it.h = declared(it, 'height', null) ?? (it.replaced ? intrinsic(it)[1] : contentHeight(it, it.w)); it.h = clampH(it, it.h, null); }
      else { it.h = it.base; it.w = declared(it, 'width', w) ?? (it.replaced ? intrinsic(it)[0] : crossWidth(it, w)); it.w = clampW(it, it.w, w); }
    }
    const crossOf = it => row ? it.h + it.m[0] + it.m[2] : it.w + it.m[1] + it.m[3];
    let cross = row ? (definiteH != null ? definiteH - vpb(b) : Math.max(0, ...items.map(crossOf))) : w;
    if (measureOnly) return row ? cross : main;
    let pos = 0, between = gap;
    const jc = s['justify-content'] || 'flex-start';
    if (autoM === 0 && free > 0) {
      if (jc === 'center') pos = free / 2; else if (jc === 'flex-end' || jc === 'end' || jc === 'right') pos = free;
      else if (jc === 'space-between' && items.length > 1) between = gap + free / (items.length - 1);
      else if (jc === 'space-around') { between = gap + free / items.length; pos = free / items.length / 2; }
      else if (jc === 'space-evenly') { between = gap + free / (items.length + 1); pos = free / (items.length + 1); }
    }
    const each = autoM && free > 0 ? free / autoM : 0;
    for (const it of items) {
      const al = (it.s['align-self'] && it.s['align-self'] !== 'auto' ? it.s['align-self'] : s['align-items']) || 'stretch';
      const autoCross = row ? (it.s.height == null || it.s.height === 'auto') : (it.s.width == null || it.s.width === 'auto');
      if (al === 'stretch' && autoCross && !it.replaced) { if (row) it.h = clampH(it, cross - it.m[0] - it.m[2], null); else it.w = clampW(it, cross - it.m[1] - it.m[3], w); }
      const c = crossOf(it);
      const off = al === 'center' ? (cross - c) / 2 : al === 'flex-end' || al === 'end' ? cross - c : al === 'baseline' ? (cross - c) / 2 : 0;
      if (row) {
        pos += it.mAuto[3] ? each : 0;
        layoutBlock(it, x + pos, y + off, w, it.w, it.h);
        pos += it.w + it.m[1] + it.m[3] + (it.mAuto[1] ? each : 0) + between;
      } else {
        pos += it.mAuto[0] ? each : 0;
        layoutBlock(it, x + off, y + pos, w, it.w, it.h);
        pos += it.h + it.m[0] + it.m[2] + (it.mAuto[2] ? each : 0) + between;
      }
    }
    return row ? cross : Math.max(main, pos - between);
  }
  const crossWidth = (it, w) => Math.min(maxContent(it), w - (it.m ? it.m[1] + it.m[3] : 0));
  function minContent(b) {
    if (b.replaced) return declared(b, 'width', null) ?? intrinsic(b)[0];
    let m = 0;
    const walk = n => { if (n.text != null) { for (const t of n.text.split(/\s+/)) if (t) m = Math.max(m, textSize(transform(t, n.s), n.s['font-size'], n.s['font-weight'])[0]); return; } if (n.children) for (const c of n.children) if (inFlow(c)) walk(c); };
    walk(b);
    return Math.min(m + hpb(b), maxContent(b));
  }
  // Absolute and fixed boxes: their containing block is the nearest positioned ancestor's padding box (the viewport for fixed).
  function layoutAbsolute(b, cb) {
    edges(b, cb.w);
    const s = b.s, fs = s['font-size'];
    const L = len(s.left, cb.w, fs), R = len(s.right, cb.w, fs), T = len(s.top, cb.h, fs), B = len(s.bottom, cb.h, fs);
    let w = declared(b, 'width', cb.w);
    if (w == null) w = L != null && R != null ? cb.w - L - R - b.m[1] - b.m[3] : Math.min(maxContent(b), Math.max(0, cb.w - (L ?? 0) - (R ?? 0) - b.m[1] - b.m[3]));
    w = clampW(b, w, cb.w);
    const x = L != null ? cb.x + L + b.m[3] : R != null ? cb.x + cb.w - R - b.m[1] - w : (b.staticPos ? b.staticPos[0] : cb.x) + b.m[3];
    let h = declared(b, 'height', cb.h);
    const ch = contentHeight(b, w);
    if (h == null) h = T != null && B != null ? cb.h - T - B - b.m[0] - b.m[2] : ch;
    h = clampH(b, h, cb.h);
    const y = T != null ? cb.y + T + b.m[0] : B != null ? cb.y + cb.h - B - b.m[2] - h : (b.staticPos ? b.staticPos[1] : cb.y) + b.m[0];
    layoutBlock(b, x - b.m[3], y - b.m[0], w + b.m[1] + b.m[3], w, h);
  }

  // ---------- paint ----------
  function paint(root, vw, vh) {
    const list = [], hits = [];
    const positioned = [];
    // clip: what clips b; outer: what clips the absolute boxes in b (an overflow box clips them only when it is positioned).
    const visit = (b, clip, outer, op) => {
      if (b.text != null || b.br) return;
      const s = b.s;
      const o = op * (s.opacity == null ? 1 : Math.max(0, Math.min(1, +s.opacity)));
      const visible = s.visibility !== 'hidden' && s.visibility !== 'collapse';
      if (b.x == null && b.display !== 'inline') return;
      // The WebGL2 canvas is drawn under the whole UI: what a browser paints before it is behind it.
      if (b.tag === 'canvas' && b.el._kind === 'webgl2') { cut = list.length; cutHits = hits.length; }
      const rect = [b.x, b.y, b.w, b.h];
      if (visible && b.display !== 'inline') { const n = list.length; box(list, b, rect, clip, o); if (b.el === document.documentElement || b.el === document.body) for (let k = n; k < list.length; k++) list[k].root = true; if (s['pointer-events'] !== 'none' && b.el !== document.documentElement && b.el !== document.body) hits.push({el: b.el, r: rect, clip}); }
      if (visible && b.display === 'inline' && b.frags) for (const r of b.frags.values()) {
        const fr = [r.x0, r.y0, r.x1 - r.x0, r.y1 - r.y0];
        box(list, b, fr, clip, o, true);
        if (s['pointer-events'] !== 'none') hits.push({el: b.el, r: fr, clip});
      }
      if (visible && b.replaced) control(list, b, clip, o);
      let inner = clip;
      // The overflow of <html> and <body> is the window's: it clips nothing here.
      if (b.el !== document.documentElement && b.el !== document.body && ((s['overflow-x'] && s['overflow-x'] !== 'visible') || (s['overflow-y'] && s['overflow-y'] !== 'visible'))) {
        const c = [b.x + b.bd[3], b.y + b.bd[0], b.w - b.bd[1] - b.bd[3], b.h - b.bd[0] - b.bd[2]];
        inner = clip ? intersect(clip, c) : c;
      }
      const forAbsolute = b.pos === 'static' ? outer : inner;
      for (const r of b.textRuns || []) if (r.s.visibility !== 'hidden') text(list, r, inner, o);
      for (const c of [...b.children, ...(b.anons || [])]) {
        if (c.text != null || c.br) continue;
        if (c.pos !== 'static' && c.pos != null) { positioned.push({b: c, clip: c.pos === 'fixed' ? null : c.pos === 'absolute' ? forAbsolute : inner, op: o, z: parseInt(c.s['z-index']) || 0, order: positioned.length}); continue; }
        visit(c, inner, forAbsolute, o);
      }
    };
    let cut = -1, cutHits = 0;
    visit(root, null, null, 1);
    // Positioned boxes after the flow content, by z-index (one stacking context: the page).
    for (let k = 0; k < positioned.length; k++) {
      const sorted = positioned.slice(k).sort((a, b) => a.z - b.z || a.order - b.order);
      positioned.length = k; positioned.push(...sorted);
      const p = positioned[k];
      visit(p.b, p.clip, p.clip, p.op);
    }
    if (cut >= 0) return {list: list.slice(cut), hits: hits.slice(cutHits)};
    // No WebGL2 canvas in the document: the engine still draws it under the UI; the page's own backgrounds would hide it.
    return {list: list.filter(i => !i.root), hits};
  }
  const intersect = (a, b) => { const x = Math.max(a[0], b[0]), y = Math.max(a[1], b[1]); return [x, y, Math.max(0, Math.min(a[0] + a[2], b[0] + b[2]) - x), Math.max(0, Math.min(a[1] + a[3], b[1] + b[3]) - y)]; };
  const R2 = v => Math.round(v * 100) / 100;
  const rgba = (c, o) => [Math.round(c[0]), Math.round(c[1]), Math.round(c[2]), R2((c[3] ?? 1) * o)];
  function box(list, b, r, clip, o, inline) {
    const s = b.s, cur = s.color;
    const bg = color(s['background-color'] ?? 'transparent', cur);
    const radius = Math.min(len(s['border-radius'], r[2], s['font-size']) ?? 0, r[2] / 2, r[3] / 2);
    if (s['border-radius'] && /\s|\//.test(s['border-radius'].trim())) note('JS_UI_CSS_UNSUPPORTED', 'border-radius with several values (the first is used)');
    if (bg && bg[3] > 0) list.push(['f', ...r.map(R2), R2(radius), rgba(bg, o), clip]);
    const img = s['background-image'];
    if (img && img !== 'none') { const g = gradient(img, cur); if (g) list.push(['g', ...r.map(R2), g.dir, g.stops.map(st => [R2(st[0]), ...rgba(st.slice(1), o)]), clip]); }
    if (!inline || true) {
      const bw = b.bd || [0, 0, 0, 0];
      if (bw.some(v => v > 0)) {
        const cols = SIDES.map(side => color(s['border-' + side + '-color'] ?? 'currentcolor', cur) || cur);
        const uniform = bw.every(v => v === bw[0]) && cols.every(c => c.join() === cols[0].join());
        if (radius > 0 && uniform) list.push(['F', ...r.map(R2), R2(radius), R2(bw[0]), rgba(cols[0], o), clip]);
        else list.push(['b', ...r.map(R2), bw.map(R2), cols.map(c => rgba(c, o)), clip]);
      }
    }
  }
  function text(list, run, clip, o) {
    const c = run.s.color; if (!c || c[3] === 0) return;
    list.push(['t', R2(run.x), R2(run.y), R2(run.w), R2(run.h), run.text, R2(run.s['font-size']), run.s['font-weight'], rgba(c, o), clip]);
  }
  function control(list, b, clip, o) {
    const el = b.el, s = b.s, r = [b.x, b.y, b.w, b.h];
    const accent = s['accent-color'] && s['accent-color'] !== 'auto' ? color(s['accent-color'], s.color) : [0, 117, 255, 1];
    if (b.tag === 'input' && el.type === 'range') {
      const min = parseFloat(el.min) || 0, max = el.max === '' ? 100 : parseFloat(el.max), v = parseFloat(el.value);
      const t = max > min ? (v - min) / (max - min) : 0, th = Math.min(16, Math.max(r[3], 12)), cy = r[1] + r[3] / 2;
      const x0 = r[0] + th / 2, x1 = r[0] + r[2] - th / 2, xt = x0 + (x1 - x0) * t;
      list.push(['f', R2(r[0]), R2(cy - 2), R2(r[2]), 4, 2, rgba([239, 239, 239, 1], o), clip]);
      list.push(['f', R2(r[0]), R2(cy - 2), R2(xt - r[0]), 4, 2, rgba(accent, o), clip]);
      list.push(['f', R2(xt - th / 2), R2(cy - th / 2), R2(th), R2(th), R2(th / 2), rgba(accent, o), clip]);
      return;
    }
    if (b.tag === 'input' && (el.type === 'checkbox' || el.type === 'radio')) {
      const rad = el.type === 'radio' ? r[2] / 2 : 2;
      if (el.checked) {
        list.push(['f', ...r.map(R2), R2(rad), rgba(accent, o), clip]);
        if (el.type === 'radio') list.push(['f', R2(r[0] + r[2] * .3), R2(r[1] + r[3] * .3), R2(r[2] * .4), R2(r[3] * .4), R2(r[2] * .2), rgba([255, 255, 255, 1], o), clip]);
        else list.push(['t', R2(r[0] + 1), R2(r[1] - 1), R2(r[2]), R2(r[3]), '✓', R2(r[3]), 700, rgba([255, 255, 255, 1], o), clip]);
      } else list.push(['F', ...r.map(R2), R2(rad), 1, rgba([118, 118, 118, 1], o), clip]);
      return;
    }
    if (b.tag === 'select') {
      const opt = el.options[el.selectedIndex];
      const lh = lineHeightOf(s), th = textSize('Xg', s['font-size'], s['font-weight'])[1];
      if (opt) list.push(['t', R2(b.x + b.bd[3] + b.pd[3]), R2(b.y + (b.h - th) / 2), R2(b.w - 20), R2(th), opt.text || ' ', R2(s['font-size']), s['font-weight'], rgba(s.color, o), clip]);
      list.push(['t', R2(b.x + b.w - 16), R2(b.y + (b.h - th) / 2), 12, R2(th), '▾', R2(s['font-size']), s['font-weight'], rgba(s.color, o), clip]);
      void lh;
      return;
    }
    if (b.tag === 'input' && (el.type === 'button' || el.type === 'submit')) {
      const th = textSize('Xg', s['font-size'], s['font-weight'])[1], tw = textSize(el.value || ' ', s['font-size'], s['font-weight'])[0];
      list.push(['f', ...r.map(R2), 2, rgba([239, 239, 239, 1], o), clip]);
      list.push(['F', ...r.map(R2), 2, 1, rgba([118, 118, 118, 1], o), clip]);
      list.push(['t', R2(b.x + (b.w - tw) / 2), R2(b.y + (b.h - th) / 2), R2(tw), R2(th), el.value || ' ', R2(s['font-size']), s['font-weight'], rgba([0, 0, 0, 1], o), clip]);
      return;
    }
    if (b.tag === 'input') {
      const th = textSize('Xg', s['font-size'], s['font-weight'])[1];
      list.push(['f', ...r.map(R2), 2, rgba([255, 255, 255, 1], o), clip]);
      list.push(['F', ...r.map(R2), 2, 1, rgba([118, 118, 118, 1], o), clip]);
      if (el.value) list.push(['t', R2(b.x + 3), R2(b.y + (b.h - th) / 2), R2(b.w - 6), R2(th), String(el.value), R2(s['font-size']), s['font-weight'], rgba(s.color, o), [b.x + 2, b.y, b.w - 4, b.h]]);
    }
  }

  // ---------- one frame ----------
  let hover = new Set(), active = new Set(), hits = [], boxes = new Map(), last = null, popup = null, hadPopup = false, styles = null, usedRules = null;
  function layout(level) {
    const vw = win.innerWidth, vh = win.innerHeight;
    styles = computeStyles(level < 2 ? usedRules : usedRules = rules(), level < 2 ? styles : null);
    const root = build(document.documentElement, styles, null);
    runs = []; absolutes = []; placed = new Map(); fragLog = [];
    if (!root) return {list: [], hits: []};
    root.pos = 'relative';
    edges(root, vw);
    layoutBlock(root, 0, 0, vw);
    // Absolutes, outermost first; each one's containing block is its nearest positioned ancestor (or the viewport).
    const viewport = {x: 0, y: 0, w: vw, h: vh};
    for (let k = 0; k < absolutes.length; k++) {
      const b = absolutes[k];
      let cb = viewport;
      if (b.pos === 'absolute') for (let a = b.el.parentElement; a; a = a.parentElement) {
        const ab = placed.get(a); if (!ab) continue;
        if (ab.pos !== 'static' || a === document.documentElement) { cb = a === document.documentElement ? viewport : {x: ab.x + ab.bd[3], y: ab.y + ab.bd[0], w: ab.w - ab.bd[1] - ab.bd[3], h: ab.h - ab.bd[0] - ab.bd[2]}; break; }
      }
      layoutAbsolute(b, cb);
    }
    // Text runs belong to the box that owns their line (merged per line and style).
    const byOwner = new Map();
    for (const r of runs) { const o = r.owner; (byOwner.get(o) || byOwner.set(o, []).get(o)).push(r); }
    for (const [o, list] of byOwner) {
      const merged = [];
      for (const r of list) {
        const p = merged[merged.length - 1];
        if (p && p.line === r.line && p.s === r.s && Math.abs(p.x + p.w - r.x) < 0.5) { p.text += r.text; p.w = r.x + r.w - p.x; continue; }
        if (r.space) continue;
        merged.push({...r});
      }
      for (const m of merged) m.text = m.text.replace(/ +$/, '');
      o.textRuns = merged.filter(m => m.text);
    }
    // Relative offsets move a box and its content (with the text runs above).
    for (const b of placed.values()) if (b.pos === 'relative' && b !== root) {
      const fs = b.s['font-size'], dx = len(b.s.left, 0, fs) ?? -(len(b.s.right, 0, fs) ?? 0), dy = len(b.s.top, 0, fs) ?? -(len(b.s.bottom, 0, fs) ?? 0);
      if (dx || dy) shift(b, dx, dy);
    }
    boxes = placed;
    return paint(root, vw, vh);
  }
  function shift(b, dx, dy) {
    if (b.x != null) { b.x += dx; b.y += dy; } // an inline box has fragments only
    for (const r of b.textRuns || []) { r.x += dx; r.y += dy; }
    for (const c of [...b.children || [], ...b.anons || []]) if ((c.x != null || c.display === 'inline') && c.pos !== 'absolute' && c.pos !== 'fixed') shift(c, dx, dy);
    if (b.frags) for (const r of b.frags.values()) { r.x0 += dx; r.x1 += dx; r.y0 += dy; r.y1 += dy; }
  }

  // The select's option list, drawn by the engine above everything (not part of the page's DOM).
  function popupList() {
    if (!popup) return [];
    const b = boxes.get(popup.select); if (!b) { popup = null; return []; }
    const el = popup.select, opts = el.options, s = b.s;
    const optStyle = o => styles.get(o) || s;
    const lh = Math.max(lineHeightOf(s), 18), w = Math.max(b.w, ...opts.map(o => textSize(o.text || ' ', s['font-size'], s['font-weight'])[0] + 16));
    let y = b.y + b.h; const h = lh * opts.length;
    if (y + h > win.innerHeight && b.y - h >= 0) y = b.y - h;
    popup.rect = [b.x, y, w, h]; popup.lh = lh;
    const list = [['f', R2(b.x), R2(y), R2(w), R2(h), 0, rgba(color(optStyle(opts[0] || el)['background-color'], s.color) || [255, 255, 255, 1], 1), null],
      ['b', R2(b.x), R2(y), R2(w), R2(h), [1, 1, 1, 1], SIDES.map(() => [118, 118, 118, 1]), null]];
    const th = textSize('Xg', s['font-size'], s['font-weight'])[1];
    opts.forEach((o, i) => {
      const os = optStyle(o), on = i === popup.hover;
      if (on) list.push(['f', R2(b.x + 1), R2(y + i * lh), R2(w - 2), R2(lh), 0, [30, 144, 255, 1], null]);
      list.push(['t', R2(b.x + 6), R2(y + i * lh + (lh - th) / 2), R2(w - 12), R2(th), o.text || ' ', R2(s['font-size']), s['font-weight'], on ? [255, 255, 255, 1] : rgba(os.color || s.color, 1), null]);
    });
    return list;
  }

  // ---------- pointer and controls ----------
  function hit(x, y) {
    for (let k = hits.length - 1; k >= 0; k--) {
      const {el, r, clip} = hits[k];
      if (x >= r[0] && y >= r[1] && x < r[0] + r[2] && y < r[1] + r[3] && (!clip || (x >= clip[0] && y >= clip[1] && x < clip[0] + clip[2] && y < clip[1] + clip[3]))) return el;
    }
    return null;
  }
  const chain = el => { const s = new Set(); for (let n = el; n && n.nodeType === 1; n = n.parentNode) s.add(n); return s; };
  const downs = new Map(); // pointer id -> the element it went down on (two fingers press two buttons)
  let drag = null;
  const fire = (el, type) => el.dispatchEvent(d => d.makeEvent(type, {bubbles: type !== 'focus' && type !== 'blur', cancelable: type === 'click'}));
  const focusable = el => ['button', 'input', 'select', 'a', 'textarea'].includes(el.localName) || el.hasAttribute('tabindex');
  function setRange(el, x) {
    const b = boxes.get(el); if (!b) return;
    const th = Math.min(16, Math.max(b.h, 12)), t = Math.max(0, Math.min(1, (x - b.x - th / 2) / Math.max(1, b.w - th)));
    const min = parseFloat(el.min) || 0, max = el.max === '' ? 100 : parseFloat(el.max);
    const before = el.value; el.value = String(min + (max - min) * t);
    if (el.value !== before) fire(el, 'input');
  }
  // Before routing: the open select list takes the pointer. Returns true when the event is consumed.
  function intercept(type, p) {
    if (!popup || !('clientX' in p)) return false;
    const [x, y, w, h] = popup.rect || [0, 0, 0, 0];
    const inside = p.clientX >= x && p.clientX < x + w && p.clientY >= y && p.clientY < y + h;
    const i = inside ? Math.floor((p.clientY - y) / popup.lh) : -1;
    if (type === 'pointermove') { popup.hover = i; return true; }
    if (type === 'pointerdown') { popup.pressed = i; if (!inside) { const sel = popup.select, b = boxes.get(sel); popup = null; if (b && p.clientX >= b.x && p.clientY >= b.y && p.clientX < b.x + b.w && p.clientY < b.y + b.h) return true; } return true; }
    if (type === 'pointerup') {
      if (inside && i >= 0) { const sel = popup.select; popup = null; if (sel.selectedIndex !== i) { sel.selectedIndex = i; fire(sel, 'input'); fire(sel, 'change'); } }
      return true;
    }
    return type === 'wheel';
  }
  // After a pointer event went through the DOM: hover, focus, click and the controls' default actions.
  function after(type, target, ev, p) {
    if (type === 'pointermove' || type === 'pointerdown' || type === 'pointerup') { const h = chain(target); if (target.localName === 'canvas' && !hits.some(x => x.el === target)) h.clear(); hover = h; }
    if (type === 'pointerleave' || type === 'pointercancel') hover = new Set();
    if (type === 'pointercancel') { downs.delete(p.pointerId ?? 1); active = new Set(); if (drag?.id === (p.pointerId ?? 1)) drag = null; }
    if (type === 'pointermove' && drag && drag.id === (p.pointerId ?? 1)) setRange(drag.el, p.clientX);
    if (type === 'pointerdown' && (p.button ?? 0) === 0) {
      downs.set(p.pointerId ?? 1, target); active = chain(target);
      {
        // A click moves the focus (to the body when the target cannot take it, the canvas included).
        const f = focusable(target) && !target.hasAttribute('disabled') ? target : document.body;
        if (document.activeElement !== f) { const old = document.activeElement; f.focus(); if (old && old !== document.body) fire(old, 'blur'); if (f !== document.body) fire(f, 'focus'); }
      }
      if (!ev.defaultPrevented && !target.hasAttribute('disabled')) {
        if (target.localName === 'input' && target.type === 'range') { drag = {el: target, start: target.value, id: p.pointerId ?? 1}; document._capture.set(p.pointerId ?? 1, target); setRange(target, p.clientX); }
        if (target.localName === 'select') popup = {select: target, hover: target.selectedIndex};
      }
    }
    if (type === 'pointerup' && (p.button ?? 0) === 0) {
      const down = downs.get(p.pointerId ?? 1); downs.delete(p.pointerId ?? 1);
      active = new Set();
      if (drag && drag.id === (p.pointerId ?? 1)) { const d = drag; drag = null; if (d.el.value !== d.start) fire(d.el, 'change'); }
      // A finger keeps its first element until it is lifted; the click needs the finger still there.
      const at = p.pointerType === 'touch' ? hit(p.clientX, p.clientY) : target;
      if (down && at && at.localName !== 'canvas') {
        let common = at; const a = chain(down); while (common && !a.has(common)) common = common.parentElement;
        if (common && common.localName !== 'canvas' && common !== document.documentElement) click(common, p);
      }
    }
  }
  // click, with the checkbox's toggle before the listeners (undone when a listener cancels), then input and change.
  function click(el, p) {
    let control = el.closest ? el.closest('input,button,select,label') : null;
    const isBox = control && control.localName === 'input' && (control.type === 'checkbox' || control.type === 'radio');
    if (isBox && control.hasAttribute('disabled')) return;
    const before = isBox ? control.checked : null;
    if (isBox) control.checked = control.type === 'radio' ? true : !before;
    const ok = el.dispatchEvent(d => d.makeEvent('click', {clientX: p.clientX, clientY: p.clientY, offsetX: p.clientX, offsetY: p.clientY, button: 0, buttons: 0, detail: 1,
      ...(p.pointerType === 'touch' ? {pointerId: p.pointerId, pointerType: 'touch', isPrimary: p.isPrimary} : {})}));
    if (isBox) {
      if (!ok) control.checked = before;
      else if (control.checked !== before) { fire(control, 'input'); fire(control, 'change'); }
      return;
    }
    if (control && control.localName === 'label' && ok) {
      const id = control.getAttribute('for'), target = id ? document.getElementById(id) : control.querySelector('input,select,button');
      if (target && target !== el) click(target, p);
    }
  }

  // ---------- DOM additions (boxes, checked, computed style) ----------
  const rectOf = el => { const b = boxes.get(el); return b ? {left: b.x, top: b.y, x: b.x, y: b.y, width: b.w, height: b.h, right: b.x + b.w, bottom: b.y + b.h} : null; };
  const baseRect = Element.prototype.getBoundingClientRect;
  Element.prototype.getBoundingClientRect = function () { return this.localName !== 'canvas' && rectOf(this) || baseRect.call(this); };
  for (const [name, f] of [['offsetWidth', b => b.w], ['offsetHeight', b => b.h], ['clientWidth', b => b.w - b.bd[1] - b.bd[3]], ['clientHeight', b => b.h - b.bd[0] - b.bd[2]], ['offsetLeft', b => b.x], ['offsetTop', b => b.y]])
    if (!Object.getOwnPropertyDescriptor(Element.prototype, name)) Object.defineProperty(Element.prototype, name, {get() { const b = boxes.get(this); return b ? f(b) : 0; }, configurable: true});
  if (!Object.getOwnPropertyDescriptor(Input.prototype, 'checked')) Object.defineProperty(Input.prototype, 'checked', {get() { return this._checked ?? this.hasAttribute('checked'); }, set(v) { this._checked = !!v; }, configurable: true});
  for (const C of [Element, Select]) if (!Object.getOwnPropertyDescriptor(C.prototype, 'disabled')) Object.defineProperty(C.prototype, 'disabled', {get() { return this.hasAttribute('disabled'); }, set(v) { v ? this.setAttribute('disabled', '') : this.removeAttribute('disabled'); }, configurable: true});
  win.getComputedStyle = el => {
    const s = (styles && styles.get(el)) || {};
    const get = p => { const v = s[p]; return v == null ? '' : Array.isArray(v) ? `rgba(${v[0]}, ${v[1]}, ${v[2]}, ${v[3]})` : p === 'font-size' ? v + 'px' : String(v); };
    return new Proxy({getPropertyValue: get}, {get: (t, k) => k in t ? t[k] : typeof k === 'string' ? get(kebab(k)) : undefined});
  };

  return {
    intercept, after,
    hit(x, y) { return hit(x, y); },
    hovered: el => hover.has(el),
    // After the frame's animation callbacks: the display list as JSON when it changed, else null.
    frame(force) {
      const level = reuse ? changes() : 2;
      if (level === 0 && !force && !popup && !hadPopup && last !== null) return null;
      hadPopup = !!popup;
      const {list, hits: h} = layout(level); hits = h;
      const all = list.concat(popupList());
      const json = JSON.stringify(all);
      if (json === last && !force) return null;
      last = json; return json;
    },
    camel,
  };
}
