// Engine.Js.Game (J9a): the page's visible HTML, drawn by the engine UI over the WebGL2 canvas.
// A small CSS engine (the page's <style> sheets, style attributes and element.style), a layout of blocks, inline text,
// basic flex rows/columns, grids (grid.js) and absolute/fixed boxes, and a display list the C# host draws with UiCanvas (rectangles,
// rounded corners, vertical/horizontal gradients and text cooked by the engine's UI font). Pointer events go to the
// element under the pointer (the canvas when no panel is there); buttons, range, checkbox and select get their
// default actions. What is outside this subset is named once in the page notes (JS_UI_*), never silently dropped.
// The list of what differs from a browser is in spec/js-backend-browser-surface-v1.md.
import {structuralPseudo, selectorParts, selectorMatch, selectorFunction, simples, directionIn, langOf, STATES} from './page.js';
import {pageSheets} from './sheets.js';
import {tree} from './mutations.js';
import {pageFonts, familiesOf} from './fonts.js';
import {installed, outlines, Context2D} from './canvas2d.js';
import {editor, isField} from './edit.js';
import {shapesOf, clipShapes, layText, draw as drawSvg, onShape, shapeBox, presented, viewBox, geometryOf, boxOf, lengthOf, pointAt} from './svg.js';
import {clipper} from './clip.js';
import {tabler, partOf} from './table.js';
import {pieces, breaks, lastOf, OBJECT} from './linebreak.js';
import {animations} from './animate.js';
import {scroller} from './scroll.js';
import {words, slashes, parseTracks, parseAreas, lines, place, sizeTracks, positions} from './grid.js';

const UA = `
html,body,div,p,h1,h2,h3,h4,h5,h6,nav,section,header,footer,main,article,aside,form,fieldset,figure,figcaption,
details,summary,address,blockquote,center,dl,dt,dd,hr,legend,menu,ul,ol,pre,hgroup,search,dialog{display:block}
li,summary{display:list-item}
head,script,style,title,meta,link,template,option,optgroup,datalist,noscript,base{display:none}
[hidden]{display:none}
:not(:root):fullscreen{position:fixed!important;inset:0!important;margin:0!important;box-sizing:border-box!important;min-width:0!important;max-width:none!important;min-height:0!important;max-height:none!important;width:100%!important;height:100%!important;transform:none!important}
html{color:#000;font-size:16px}
body{margin:8px}
p{margin:1em 0}
h1{font-size:2em;font-weight:bold;margin:.67em 0}
h2{font-size:1.5em;font-weight:bold;margin:.83em 0}
h3{font-size:1.17em;font-weight:bold;margin:1em 0}
h4{font-weight:bold;margin:1.33em 0}
h5{font-size:.83em;font-weight:bold;margin:1.67em 0}
h6{font-size:.67em;font-weight:bold;margin:2.33em 0}
blockquote,figure{margin:1em 40px}
dl{margin:1em 0}
dd{margin-left:40px}
hr{color:gray;border:1px inset;margin:.5em auto;overflow:hidden}
fieldset{margin:0 2px;padding:.35em .75em .625em;border:2px groove #c0c0c0;min-width:min-content}
legend{padding:0 2px}
code,kbd,samp,tt{font-family:monospace}
rt{display:block;font-size:50%;text-align:center;line-height:normal;white-space:nowrap}
rp{display:none}
summary{list-style:disclosure-closed inside}
details[open]>summary{list-style-type:disclosure-open}
progress,meter{display:inline-block;box-sizing:border-box;width:10em;height:1em;vertical-align:-.2em}
meter{width:5em}
dialog{position:absolute;left:0;right:0;width:fit-content;height:fit-content;margin:auto;border:medium solid;padding:1em;background-color:#fff;color:#000}
dialog:not([open]){display:none}
dialog:modal{position:fixed;top:0;bottom:0;max-width:calc(100% - 6px - 2em);max-height:calc(100% - 6px - 2em);overflow:auto}
dialog::backdrop{background-color:rgba(0,0,0,.1)}
b,strong,th{font-weight:bold}
table{display:table;box-sizing:border-box;border-spacing:2px;border-collapse:separate}
thead{display:table-header-group;vertical-align:middle}
tbody{display:table-row-group;vertical-align:middle}
tfoot{display:table-footer-group;vertical-align:middle}
tr{display:table-row;vertical-align:inherit}
td,th{display:table-cell;vertical-align:inherit;padding:1px}
th{text-align:-internal-center}
caption{display:table-caption;text-align:center}
col{display:table-column}
colgroup{display:table-column-group}
small{font-size:smaller}
sub{vertical-align:sub;font-size:smaller}
sup{vertical-align:super;font-size:smaller}
a{color:#0000ee;cursor:pointer}
pre{font-family:monospace;white-space:pre;margin:1em 0}
ul,ol,menu{margin:1em 0;padding-inline-start:40px}
ul,menu{list-style-type:disc}
ol{list-style-type:decimal}
ul ul,ul ol,ol ul,ol ol,menu ul,ul menu{margin-top:0;margin-bottom:0}
ul ul,ol ul{list-style-type:circle}
ul ul ul,ul ol ul,ol ul ul,ol ol ul{list-style-type:square}
audio,source{display:none}
button,select{display:inline-block;font-size:13.333px;font-weight:400;line-height:normal;text-shadow:none;text-transform:none;color:#000;border:2px outset #000;border-radius:0;background-color:#efefef;padding:1px 6px;text-align:center}
select{white-space:nowrap}
button:disabled{color:rgba(16,16,16,.3);background-color:rgba(239,239,239,.3);border-color:rgba(118,118,118,.3)}
select:disabled{color:#6d6d6d;opacity:.7}
button,select,input{letter-spacing:normal}
button,select,input[type=search]{box-sizing:border-box}
select{background-color:#fff;border:1px solid #767676;border-radius:0;padding:0;text-align:left}
input,textarea{display:inline-block;font-size:13.333px;font-weight:400;line-height:normal;text-transform:none;text-align:start;text-shadow:none;color:#000;background-color:#fff;border:2px inset #767676;padding:1px 2px;white-space:pre}
textarea{border:1px solid #767676;padding:2px;white-space:pre-wrap;letter-spacing:normal}
input:disabled,textarea:disabled{color:#545454;background-color:rgba(239,239,239,.3);border-color:rgba(118,118,118,.3)}
input[type=range],input[type=checkbox],input[type=radio],input[type=button],input[type=submit],input[type=reset]{border:none;padding:0;background-color:transparent}
input[type=hidden]{display:none}
::placeholder{color:#757575}
:focus-visible{outline:1px auto #101010}
input[type=range]{width:129px;height:16px;margin:2px}
input[type=checkbox],input[type=radio]{width:13px;height:13px;margin:3px 3px 3px 4px}
label{cursor:default}
svg{overflow:hidden}
`;

const INHERITED = new Set(['color', 'font-size', 'font-weight', 'font-family', 'font-style', 'line-height', 'white-space', 'text-align', 'direction',
  'visibility', 'pointer-events', 'letter-spacing', 'accent-color', 'caret-color', 'cursor', 'text-transform', 'word-break', 'overflow-wrap', 'text-shadow',
  'fill', 'fill-opacity', 'fill-rule', 'stroke', 'stroke-opacity', 'stroke-width', 'stroke-linecap', 'stroke-linejoin', 'stroke-miterlimit', 'stroke-dasharray', 'stroke-dashoffset', 'clip-rule', 'paint-order', 'text-anchor', 'dominant-baseline',
  'border-collapse', 'border-spacing', 'caption-side', 'empty-cells', 'list-style-type', 'list-style-position', 'scrollbar-color']);
const RADII = ['top-left', 'top-right', 'bottom-right', 'bottom-left'].map(c => `border-${c}-radius`), MASK = ['image', 'position', 'size', 'repeat', 'origin', 'clip', 'composite', 'mode'];
const SVG_LENGTHS = ['stroke-width', 'stroke-dashoffset', 'cx', 'cy', 'r', 'x', 'y', 'rx', 'ry'], SVG_UNITS = ['fill-opacity', 'stroke-opacity', 'stop-opacity'];
const SUPPORTED = new Set(['display', 'position', 'top', 'right', 'bottom', 'left', 'width', 'height', 'min-width', 'min-height', 'max-width',
  'max-height', 'aspect-ratio', 'float', 'clear', 'column-count', 'column-width', 'column-rule-width', 'column-rule-style', 'column-rule-color', 'column-fill', 'break-inside', 'list-style-type', 'list-style-position', 'font-family', 'margin-top', 'margin-right', 'margin-bottom', 'margin-left', 'padding-top', 'padding-right', 'padding-bottom', 'padding-left',
  'border-top-width', 'border-right-width', 'border-bottom-width', 'border-left-width', 'border-top-color', 'border-right-color',
  'border-bottom-color', 'border-left-color', 'border-top-style', 'border-right-style', 'border-bottom-style', 'border-left-style',
  ...RADII, 'filter', 'backdrop-filter', 'clip-path', 'clip-rule', 'mask-type', 'paint-order', 'text-anchor', 'dominant-baseline', 'baseline-shift', ...MASK.map(p => 'mask-' + p), 'background-color', 'background-image', 'color', 'font-size', 'font-weight', 'opacity', 'visibility', 'line-height',
  'white-space', 'text-align', 'direction', 'box-sizing', 'flex-direction', 'flex-grow', 'flex-shrink', 'flex-basis', 'align-items', 'align-self',
  'justify-content', 'row-gap', 'column-gap', 'z-index', 'pointer-events', 'accent-color', 'overflow-x', 'overflow-y', 'flex-wrap',
  'font-style', 'font-family', 'text-transform', 'box-shadow', 'text-shadow', 'object-fit', 'letter-spacing', 'word-break', 'overflow-wrap', 'vertical-align', 'content', 'order',
  'background-position', 'background-size', 'background-repeat', 'background-origin', 'appearance', // appearance: only the room for a number's arrows
  'touch-action', 'scroll-behavior', 'overscroll-behavior-x', 'overscroll-behavior-y', 'scrollbar-width', 'scrollbar-color', 'scrollbar-gutter', ...['top', 'right', 'bottom', 'left'].flatMap(p => ['scroll-margin-' + p, 'scroll-padding-' + p]), // scroll.js
  'border-collapse', 'border-spacing', 'caption-side', 'empty-cells', 'table-layout', 'align-content', 'justify-items', 'justify-self', 'grid-template-columns', 'grid-template-rows', 'grid-template-areas', 'grid-auto-columns',
  'grid-auto-rows', 'grid-auto-flow', 'grid-column-start', 'grid-column-end', 'grid-row-start', 'grid-row-end',
  'transition-property', 'transition-duration', 'transition-timing-function', 'transition-delay', 'transform', 'transform-origin', 'translate', 'rotate', 'scale',
  'fill', 'fill-rule', 'stroke', 'stroke-linecap', 'stroke-linejoin', 'stroke-miterlimit', 'stroke-dasharray', 'stop-color', 'vector-effect', 'transform-box', 'outline-color', 'outline-style', 'outline-width', 'outline-offset', 'caret-color', ...SVG_LENGTHS, ...SVG_UNITS,
  ...['name', 'duration', 'timing-function', 'delay', 'iteration-count', 'direction', 'fill-mode', 'play-state'].map(p => 'animation-' + p)]);
// No visible effect in this surface, by design (documented in the spec, no note): text is in the engine's UI font or the page's own fonts (fonts.js).
const QUIET = new Set(['cursor', 'user-select', '-webkit-user-select', '-moz-user-select', '-ms-user-select',
  '-webkit-font-smoothing', '-moz-osx-font-smoothing', '-webkit-backdrop-filter', // which Chrome does not read either
  '-moz-appearance', 'will-change', 'backface-visibility', '-webkit-backface-visibility', 'transform-style', 'resize', '-webkit-tap-highlight-color',
  'tab-size', '-webkit-text-size-adjust', 'text-size-adjust', 'text-rendering', 'font-variant-numeric', 'font-feature-settings',
  '-webkit-overflow-scrolling', 'content-visibility', 'speak', 'color-scheme', 'orphans', 'widows']);
// The properties by the direction of the text: [for both ends or the start, for the end], where it goes to the right; turned(p): to the left.
const LOGICAL = {'inline-size': ['width'], 'block-size': ['height'], 'min-inline-size': ['min-width'], 'min-block-size': ['min-height'], 'max-inline-size': ['max-width'], 'max-block-size': ['max-height'], 'overflow-inline': ['overflow-x'], 'overflow-block': ['overflow-y'],
  'border-start-start-radius': ['border-top-left-radius'], 'border-start-end-radius': ['border-top-right-radius'], 'border-end-start-radius': ['border-bottom-left-radius'], 'border-end-end-radius': ['border-bottom-right-radius'], 'page-break-inside': ['break-inside'], 'grid-row-gap': ['row-gap'], 'grid-column-gap': ['column-gap']};
for (const [way, a, b] of [['block', 'top', 'bottom'], ['inline', 'left', 'right']]) {
  for (const [name, of] of [['margin', s => 'margin-' + s], ['padding', s => 'padding-' + s], ['inset', s => s], ['border', s => 'border-' + s]]) Object.assign(LOGICAL, {[`${name}-${way}`]: [of(a), of(b)], [`${name}-${way}-start`]: [of(a)], [`${name}-${way}-end`]: [of(b)]});
  for (const p of ['width', 'style', 'color']) Object.assign(LOGICAL, {[`border-${way}-${p}`]: [`border-${a}-${p}`, `border-${b}-${p}`], [`border-${way}-start-${p}`]: [`border-${a}-${p}`], [`border-${way}-end-${p}`]: [`border-${b}-${p}`]});
}
const turnedProps = new Map(), turned = p => { let v = turnedProps.get(p); if (!v) turnedProps.set(p, v = p.replace(/left|right/, q => q === 'left' ? 'right' : 'left')); return v; };
const WHOLE = new Set(['border-block', 'border-inline']); // one value for both ends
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
const WS = /[ \t\n\r\f]+/g;

const TRANSFORMS = ['transform', 'translate', 'rotate', 'scale'];
// CSS transitions: the properties that move, their initial values and the groups of transition-property.
const COLORS = ['color', 'background-color', 'fill', 'stroke', 'stop-color', ...SIDES.map(s => `border-${s}-color`)];
const LENGTHS = ['width', 'height', 'min-width', 'min-height', 'max-width', 'max-height', ...SIDES, ...SIDES.map(s => 'margin-' + s), ...SIDES.map(s => 'padding-' + s),
  ...SIDES.map(s => `border-${s}-width`), ...RADII, 'row-gap', 'column-gap', 'flex-basis', 'line-height', ...SVG_LENGTHS];
const LAYERED = ['background-position', 'background-size', 'mask-position', 'mask-size'];
const MOVING = [...COLORS, ...LENGTHS, ...LAYERED, 'font-size', 'letter-spacing', 'opacity', ...SVG_UNITS, 'stroke-dasharray', 'flex-grow', 'flex-shrink', 'box-shadow', 'text-shadow', 'visibility', 'filter', 'backdrop-filter', 'clip-path', ...TRANSFORMS];
const INITIAL = {fill: 'black', stroke: 'none', 'stop-color': 'black', 'fill-opacity': '1', 'stroke-opacity': '1', 'stop-opacity': '1', 'stroke-width': '1px', 'stroke-dashoffset': '0px', 'stroke-dasharray': 'none', cx: '0px', cy: '0px', r: '0px', x: '0px', y: '0px', rx: 'auto', ry: 'auto', transform: 'none', translate: 'none', rotate: 'none', scale: 'none', opacity: '1', 'flex-grow': '0', 'flex-shrink': '1', 'background-color': 'transparent', ...Object.fromEntries(RADII.map(p => [p, '0px'])), filter: 'none', 'backdrop-filter': 'none', 'clip-path': 'none', 'mask-image': 'none', 'mask-position': '0% 0%', 'mask-size': 'auto', 'box-shadow': 'none', 'text-shadow': 'none', 'letter-spacing': 'normal', 'background-position': '0% 0%', 'background-size': 'auto',
  'min-width': 'auto', 'min-height': 'auto', 'max-width': 'none', 'max-height': 'none', 'flex-basis': 'auto', width: 'auto', height: 'auto', 'row-gap': '0px', 'column-gap': '0px',
  ...Object.fromEntries(SIDES.flatMap(s => [[s, 'auto'], ['margin-' + s, '0px'], ['padding-' + s, '0px'], [`border-${s}-width`, 'medium'], [`border-${s}-color`, 'currentcolor']]))};
const GROUPS = {all: MOVING, margin: SIDES.map(s => 'margin-' + s), padding: SIDES.map(s => 'padding-' + s), inset: SIDES, gap: ['row-gap', 'column-gap'],
  flex: ['flex-grow', 'flex-shrink', 'flex-basis'], font: ['font-size', 'line-height'], background: ['background-color', 'background-position', 'background-size'], mask: ['mask-position', 'mask-size'], 'border-radius': RADII,
  border: SIDES.flatMap(s => [`border-${s}-width`, `border-${s}-color`]), 'border-color': SIDES.map(s => `border-${s}-color`), 'border-width': SIDES.map(s => `border-${s}-width`),
  ...Object.fromEntries(SIDES.map(s => ['border-' + s, [`border-${s}-width`, `border-${s}-color`]]))};
// The functions of filter: what a missing value stands for, the value that changes nothing, and the highest one.
const FILTERS = {blur: ['0px', '0px'], 'drop-shadow': [null, '0px 0px 0px transparent'], 'hue-rotate': ['0deg', '0deg'], brightness: [1, 1], contrast: [1, 1], saturate: [1, 1], opacity: [1, 1, 1], grayscale: [1, 0, 1], sepia: [1, 0, 1], invert: [1, 0, 1]};
// The older names with a prefix (style.webkitFilter has no dash before it).
const plainName = p => /^-?webkit-(appearance|filter|clip-path|mask|border)/.test(p) ? p.replace(/^-?webkit-/, '') : p;
const EASE = {ease: [.25, .1, .25, 1], linear: [0, 0, 1, 1], 'ease-in': [.42, 0, 1, 1], 'ease-out': [0, 0, .58, 1], 'ease-in-out': [.42, 0, .58, 1]};

export function installUi({document, win, measure, image, advances, clipboard, textInput, Element, Input, Select}) {
  const notes = document._notes;
  const noted = new Set();
  const note = (code, what) => { const k = code + ': ' + what; if (!noted.has(k)) { noted.add(k); notes.add(k); } };

  // ---------- CSS ----------
  let order = 0;
  const keyframes = new Map(); // name -> [{media, frames: [{offset, decls, ease}]}], the last one that applies is used
  function parseKeyframes(name, body, media) {
    const frames = [];
    for (const m of body.matchAll(/([^{}]+)\{([^{}]*)\}/g)) {
      const decls = parseDecls(m[2]), ease = decls.find(d => d.prop === 'animation-timing-function')?.value;
      for (const at of m[1].split(',')) { const k = at.trim().toLowerCase(), offset = k === 'from' ? 0 : k === 'to' ? 1 : /^[\d.]+%$/.test(k) ? parseFloat(k) / 100 : NaN; if (offset >= 0 && offset <= 1) frames.push({offset, decls: decls.filter(d => !d.prop.startsWith('animation')), ease}); }
    }
    frames.sort((a, b) => a.offset - b.offset);
    keyframes.set(name, [...(keyframes.get(name) || []), {media, frames}]);
  }
  function parseSheet(text, origin) {
    const rules = [];
    text = text.replace(/("(?:\\.|[^"\\\n])*"|'(?:\\.|[^'\\\n])*')|\/\*[\s\S]*?\*\//g, (m, string) => string ?? '');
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
          else if (/^(-webkit-)?keyframes$/i.test(m[1])) { const from = i; skipBlock(); parseKeyframes(m[2].trim().replace(/^["']|["']$/g, ''), text.slice(from, i - 1), media); }
          else { if (!/^font-face$/i.test(m[1])) note('JS_UI_CSS_UNSUPPORTED', '@' + m[1]); skipBlock(); } // @font-face: fonts.js
          continue;
        }
        const open = text.indexOf('{', i); if (open < 0) return;
        const close = blockEnd(text, open);
        const sel = text.slice(i, open).trim(), body = text.slice(open + 1, close < 0 ? text.length : close);
        i = close < 0 ? text.length : close + 1;
        const decls = parseDecls(body);
        for (const s of splitTop(sel)) {
          const c = compileSelector(s);
          if (c) rules.push({match: c.match, tag: c.tag, id: c.id, cls: c.cls, spec: c.spec, pseudo: c.pseudo, decls, origin, order: order++, media});
        }
      }
    }
    block(null);
    return rules;
  }
  // The } of a rule, not one in a string.
  function blockEnd(text, k) {
    for (let quote = ''; k < text.length; k++) { const c = text[k]; if (quote) { if (c === '\\') k++; else if (c === quote) quote = ''; } else if (c === '"' || c === "'") quote = c; else if (c === '}') return k; }
    return -1;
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
      out.push({prop: plainName(prop), value, important});
    }
    return out;
  }
  function splitDecls(body) {
    const out = []; let depth = 0, start = 0, quote = null;
    for (let k = 0; k < body.length; k++) {
      const c = body[k];
      if (quote) { if (c === '\\') k++; else if (c === quote) quote = null; continue; }
      if (c === '"' || c === "'") quote = c; else if (c === '(') depth++; else if (c === ')') depth--; else if (c === ';' && !depth) { out.push(body.slice(start, k)); start = k + 1; }
    }
    out.push(body.slice(start));
    return out;
  }
  // Compound selectors joined by descendant (space), child (>) and sibling (+ ~) combinators; ::before or ::after at the end.
  function compileSelector(s) {
    const parts = selectorParts(s);
    if (!parts) { note('JS_UI_SELECTOR_UNSUPPORTED', '"' + s + '" (the rule is not applied)'); return null; }
    const chain = []; let spec = [0, 0, 0], pseudo = null, last = null; // last: the compound of the element itself: the tag, id and class it must have, if the selector says them
    for (const p of parts) {
      const c = compound(p.text, s); if (!c) return null;
      if (pseudo) { note('JS_UI_SELECTOR_UNSUPPORTED', '"' + s + '" (the rule is not applied)'); return null; }
      pseudo = c.pseudo; last = c; spec = spec.map((v, j) => v + c.spec[j]); chain.push({test: c.test, comb: p.comb});
    }
    return {match: selectorMatch(chain), spec, pseudo, tag: last.tag, id: last.id, cls: last.cls};
  }
  function compound(t, whole) {
    const parts = simples(t);
    if (!parts) { note('JS_UI_SELECTOR_UNSUPPORTED', '"' + whole + '" (the rule is not applied)'); return null; }
    const spec = [0, 0, 0], tests = []; let element = null, named = null, id = null, cls = null;
    for (const p of parts) {
      if (p === '*') continue;
      if (/^::?(before|after)$/i.test(p) && !element) { element = p.replace(/:/g, '').toLowerCase(); spec[2]++; continue; }
      if (/^::(backdrop|marker|-webkit-details-marker)$/i.test(p) && !element) { element = /backdrop/i.test(p) ? 'backdrop' : 'marker'; spec[2]++; continue; }
      if (/^::-webkit-scrollbar(-thumb|-track|-corner)?$/i.test(p) && !element) { element = p.slice(16).toLowerCase().replace('-', ':'); spec[2]++; continue; }
      if (element === 'bar:thumb' && /^:(hover|active)$/i.test(p)) { element = 'bar' + p.toLowerCase(); spec[1]++; continue; }
      if (element) { note('JS_UI_SELECTOR_UNSUPPORTED', '"' + whole + '" (after ::' + element + '; the rule is not applied)'); return null; }
      if (/^::(-webkit-input-)?placeholder$/i.test(p) || /^::selection$/i.test(p)) { element = /selection/i.test(p) ? 'selection' : 'placeholder'; spec[2]++; continue; }
      if (p.startsWith('::')) { note('JS_UI_SELECTOR_UNSUPPORTED', '"' + whole + '" (pseudo-element ' + p + '; the rule is not applied)'); return null; }
      if (p[0] === '#') { spec[0]++; if (!element) id ??= p.slice(1); tests.push(el => el.id === p.slice(1)); continue; }
      if (p[0] === '.') { spec[1]++; if (!element) cls ??= p.slice(1); tests.push(el => el.classList.contains(p.slice(1))); continue; }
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
        const name = p.slice(1).replace(/\([\s\S]*$/, '').toLowerCase(), arg = (/^[^(]*\(([\s\S]*)\)$/.exec(p) || [])[1];
        const f = selectorFunction(name, arg, selectorIn);
        if (f) { const own = name.startsWith('nth') ? 1 : 0; spec.forEach((v, j) => { spec[j] = v + f.spec[j] + (j === 1 ? own : 0); }); tests.push(f.test); continue; }
        spec[1]++; const t2 = pseudo(name, arg, whole); if (!t2) return null;
        tests.push(t2); continue;
      }
      spec[2]++; const tag = named = p.toLowerCase(); tests.push(el => el.localName === tag);
    }
    return {spec, pseudo: element, tag: named, id, cls, test: el => tests.every(f => f(el))};
  }
  const selectorIn = s => { const c = compileSelector(s); return c && !c.pseudo ? {test: c.match, spec: c.spec} : null; };
  function pseudo(name, arg, whole) {
    switch (name) {
      case 'hover': return el => hover.has(el);
      case 'active': return el => active.has(el);
      case 'focus-visible': return el => STATES[':focus'](el) && !!el._ring;
    }
    // J21b: :empty, :root, :first-child, :nth-child(an+b), :checked, :disabled, :invalid, ... as querySelector matches them (page.js).
    if (arg === undefined && STATES[':' + name]) return STATES[':' + name];
    const t = structuralPseudo(name, arg);
    if (typeof t === 'function') return t;
    note('JS_UI_SELECTOR_UNSUPPORTED', '"' + whole + '" (:' + name + (arg !== undefined ? '(' + arg + ')' : '') + (t ? ': ' + t : '') + '; the rule is not applied)');
    return null;
  }
  // Media queries: a list of types and features joined by and, not and or, with ranges (400px <= width < 900px).
  const touch = /iPhone|iPad|Android/.test(win.navigator?.userAgent ?? '') || win.navigator?.maxTouchPoints > 0;
  const FEATURES = {'prefers-color-scheme': 'light', 'prefers-reduced-motion': 'no-preference', 'prefers-reduced-transparency': 'no-preference', 'prefers-reduced-data': 'no-preference', 'prefers-contrast': 'no-preference', 'forced-colors': 'none', 'inverted-colors': 'none', scripting: 'enabled', update: 'fast', scan: 'progressive',
    'display-mode': 'browser', 'overflow-block': 'scroll', 'overflow-inline': 'scroll', hover: touch ? 'none' : 'hover', 'any-hover': touch ? 'none' : 'hover', pointer: touch ? 'coarse' : 'fine', 'any-pointer': touch ? 'coarse' : 'fine', 'color-gamut': 'srgb', 'dynamic-range': 'standard', 'video-dynamic-range': 'standard'};
  const amount = v => { v = v.trim(); const r = /^([\d.]+)\s*\/\s*([\d.]+)$/.exec(v), d = /^([\d.]+)(dppx|x|dpi|dpcm)$/.exec(v); return r ? r[1] / r[2] : d ? d[1] / {dppx: 1, x: 1, dpi: 96, dpcm: 96 / 2.54}[d[2]] : math(v, null, 16, 16); };
  function feature(s) {
    const w = win.innerWidth, h = win.innerHeight, dpr = win.devicePixelRatio || 1, sizes = {width: w, height: h, 'device-width': w, 'device-height': h, 'aspect-ratio': w / h, 'device-aspect-ratio': w / h, resolution: dpr, '-webkit-device-pixel-ratio': dpr, color: 8, 'color-index': 0, monochrome: 0, grid: 0};
    const no = () => { note('JS_UI_CSS_UNSUPPORTED', '@media (' + s + ') (treated as not matching)'); return false; }, test = (a, how, b) => how === '<' ? a < b : how === '>' ? a > b : how === '<=' ? a <= b + 1e-6 : how === '>=' ? a >= b - 1e-6 : Math.abs(a - b) < 1e-3;
    const m = /^([\w-]+)\s*:\s*(.+)$/.exec(s);
    if (m) {
      const [, name, v] = m, side = /^(-webkit-)?(min|max)-(.+)$/.exec(name), k = side ? (side[1] ?? '') + side[3] : name;
      if (k in sizes) { const n = amount(v); return n == null ? no() : test(sizes[k], side ? side[2] === 'min' ? '>=' : '<=' : '=', n); }
      if (k === 'orientation') return (w > h) === (v === 'landscape'); if (name === 'any-hover' || name === 'any-pointer' || name === 'color-gamut') return FEATURES[name] === v; return name in FEATURES ? FEATURES[name] === v : no();
    }
    if (/[<>=]/.test(s)) {
      const p = s.split(/\s*(<=|>=|<|>|=)\s*/), value = v => v in sizes ? sizes[v] : amount(v); if (p.length !== 3 && p.length !== 5) return no();
      const n = p.map((v, k) => k % 2 ? v : value(v)); return n.some(v => v == null) ? no() : test(n[0], n[1], n[2]) && (p.length === 3 || test(n[2], n[3], n[4]));
    }
    return s in sizes ? sizes[s] > 0 : s in FEATURES ? !['none', 'no-preference'].includes(FEATURES[s]) : s === 'orientation' || no();
  }
  // At the words of a condition outside of its brackets.
  const joined = (s, word) => { const out = []; let depth = 0, from = 0; for (let k = 0; k < s.length; k++) { if (s[k] === '(') depth++; else if (s[k] === ')') depth--; else if (!depth && /[\s)]/.test(s[k - 1] ?? '') && s.startsWith(word, k) && /[\s(]/.test(s[k + word.length] ?? '')) { out.push(s.slice(from, k)); from = k + word.length; k = from - 1; } } out.push(s.slice(from)); return out.map(v => v.trim()); };
  function condition(s) {
    s = s.trim(); if (!s) return true; const either = joined(s, 'or'); if (either.length > 1) return either.some(condition); const both = joined(s, 'and'); if (both.length > 1) return both.every(condition);
    if (/^not[\s(]/.test(s)) return !condition(s.slice(3)); if (/^only\s/.test(s)) return condition(s.slice(5));
    if (s[0] === '(' && s.endsWith(')')) { const v = s.slice(1, -1).trim(); return /^(\(|not[\s(])/.test(v) ? condition(v) : feature(v); }
    return s === 'screen' || s === 'all';
  }
  const answers = new Map(); let answered = ''; // the last answers: they change with the window only
  function matchMedia(q) {
    const at = win.innerWidth + 'x' + win.innerHeight + '@' + win.devicePixelRatio; if (at !== answered) { answered = at; answers.clear(); } let r = answers.get(q);
    if (r === undefined) answers.set(q, r = splitTop(q.toLowerCase()).some(one => { const m = /^not\s+(?!\()([\s\S]*)$/.exec(one); return m ? !condition(m[1]) : condition(one); }) || !q.trim()); return r;
  }
  const asked = new Set(); // the lists a page listens to
  class MediaQueryList extends (globalThis.EventTarget) {
    constructor(q) { super(); this.media = q; this.onchange = null; this._was = this.matches; }
    get matches() { return matchMedia(this.media); }
    addEventListener(type, fn, o) { asked.add(this); super.addEventListener(type, fn, o); } addListener(fn) { this.addEventListener('change', fn); } removeListener(fn) { this.removeEventListener('change', fn); }
    set onchange(f) { this._on = f; if (f) asked.add(this); } get onchange() { return this._on; }
  }
  const askedFrame = () => { for (const l of asked) if (l.matches !== l._was) { l._was = l.matches; const e = new Event('change'); e.matches = l._was; e.media = l.media; l.dispatchEvent(e); try { l._on?.call(l, e); } catch (x) { if (!globalThis.__pageError) throw x; globalThis.__pageError(x); } } };
  win.matchMedia = q => new MediaQueryList(String(q));

  const uaRules = parseSheet(UA, 0);
  let sheetMoves = false, sheetKey = null, pageRules = [], allRules = null;
  function rules() {
    pageFonts.sync(); const sheets = pageSheets(document);
    if (sheets !== sheetKey) { sheetKey = sheets; keyframes.clear(); pageRules = sheets.flatMap(s => parseSheet(s.media ? `@media ${s.media}{${s.text}}` : s.text, 1)); sheetMoves = sheets.some(s => /transition|animation/.test(s.text)); allRules = [...uaRules, ...pageRules]; }
    return allRules ??= [...uaRules, ...pageRules];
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
      out.push({prop: k.startsWith('--') ? k : plainName(kebab(k)), value: String(v), important: false});
    }
    return out;
  }
  function expand(prop, value, set) {
    const parts = splitValues(value);
    const box = (name, suffix = '') => { const [a, b = a, c = a, d = b] = parts; set(name + '-top' + suffix, a); set(name + '-right' + suffix, b); set(name + '-bottom' + suffix, c); set(name + '-left' + suffix, d); };
    switch (prop) {
      case 'margin': case 'padding': case 'scroll-margin': case 'scroll-padding': return box(prop);
      case 'overscroll-behavior': set(prop + '-x', parts[0]); set(prop + '-y', parts[1] ?? parts[0]); return;
      case 'inset': { const [a, b = a, c = a, d = b] = parts; set('top', a); set('right', b); set('bottom', c); set('left', d); return; }
      case 'border-width': return box('border', '-width');
      case 'border-color': return box('border', '-color');
      case 'border-style': return box('border', '-style');
      case 'border-radius': { // across / down, from the top left
        const [a, b = a] = slashes(value).map(v => { const [w, x = w, y = w, z = x] = words(v); return [w, x, y, z]; });
        RADII.forEach((p, k) => set(p, a[k] === b[k] ? a[k] : a[k] + ' ' + b[k])); return;
      }
      case 'mask': {
        const l = Object.fromEntries(MASK.map(p => [p, []]));
        for (const layer of splitTop(value)) {
          const at = [], size = [], repeat = [], box = []; let picture = 'none', sized = false, how = 'add', mode = 'match-source';
          for (const p of words(layer.replace(/(\([^()]*(?:\([^()]*\)[^()]*)*\)|"[^"]*"|'[^']*')|\//g, (m, kept) => kept ?? ' / '))) {
            const q = p.toLowerCase();
            if (q === '/') sized = true; else if (/^(url|image-set|[\w-]*gradient)\(/.test(q)) picture = p; else if (q === 'none') continue;
            else if (/^(no-repeat|repeat|repeat-x|repeat-y|space|round)$/.test(q)) repeat.push(q); else if (/-box$|^no-clip$/.test(q)) box.push(q);
            else if (/^(add|subtract|intersect|exclude)$/.test(q)) how = q; else if (/^(alpha|luminance|match-source)$/.test(q)) mode = q;
            else if (sized && size.length < 2 && /^(cover|contain|auto|[-+.\d]|(?:calc|min|max|clamp)\()/.test(q)) size.push(q); else if (/^(left|right|top|bottom|center|[-+.\d]|(?:calc|min|max|clamp)\()/.test(q)) at.push(q);
          }
          const v = {image: picture, position: at.join(' ') || '0% 0%', size: size.join(' ') || 'auto', repeat: repeat.join(' ') || 'repeat', origin: box.find(b => b !== 'no-clip') ?? 'border-box', clip: box.at(-1) ?? 'border-box', composite: how, mode};
          for (const p of MASK) l[p].push(v[p]);
        }
        for (const p of MASK) set('mask-' + p, l[p].every(v => v === l[p][0]) && (p !== 'image' || l[p][0] === 'none') ? l[p][0] : l[p].join(', '));
        return;
      }
      case 'border': case 'border-top': case 'border-right': case 'border-bottom': case 'border-left': {
        const sides = prop === 'border' ? SIDES : [prop.slice(7)];
        let w = 'medium', s = 'none', c = 'currentcolor';
        for (const p of parts) { if (/^(none|hidden|solid|dashed|dotted|double|groove|ridge|inset|outset)$/i.test(p)) s = p.toLowerCase(); else if (/^([\d.]+(px|em|rem)?|thin|medium|thick)$/i.test(p)) w = p; else c = p; }
        for (const side of sides) { set('border-' + side + '-width', w); set('border-' + side + '-style', s); set('border-' + side + '-color', c); }
        return;
      }
      case 'background': {
        // One layer per comma, the first on top; the color is the last one's.
        const l = {image: [], position: [], size: [], repeat: [], origin: []}; let last = 'transparent';
        for (const layer of splitTop(value)) {
          const at = [], size = [], repeat = [], box = []; let picture = 'none', c = null, sized = false;
          for (const p of words(layer.replace(/(\([^()]*(?:\([^()]*\)[^()]*)*\)|"[^"]*"|'[^']*')|\//g, (m, kept) => kept ?? ' / '))) {
            const q = p.toLowerCase();
            if (q === '/') sized = true; else if (/^(url|image-set|[\w-]*gradient)\(/.test(q)) picture = p; else if (q === 'none') continue;
            else if (/^(no-repeat|repeat|repeat-x|repeat-y|space|round)$/.test(q)) repeat.push(q); else if (/^(fixed|scroll|local)$/.test(q)) continue;
            else if (/^(border|padding|content)-box$/.test(q)) box.push(q);
            else if (sized && size.length < 2 && /^(cover|contain|auto|[-+.\d]|(?:calc|min|max|clamp)\()/.test(q)) size.push(q);
            else if (/^(left|right|top|bottom|center|[-+.\d]|(?:calc|min|max|clamp)\()/.test(q)) at.push(q); else c = p;
          }
          l.image.push(picture); l.position.push(at.join(' ') || '0% 0%'); l.size.push(size.join(' ') || 'auto'); l.repeat.push(repeat.join(' ') || 'repeat'); l.origin.push(box[0] ?? 'padding-box');
          last = c ?? 'transparent';
        }
        set('background-color', last);
        for (const k in l) set('background-' + k, l[k].every(v => v === l[k][0]) && (k !== 'image' || l[k][0] === 'none') ? l[k][0] : l[k].join(', '));
        return;
      }
      case 'font': {
        if (/^(inherit|initial|unset|revert)$/i.test(value.trim())) { for (const p of ['font-style', 'font-weight', 'font-size', 'line-height', 'font-family']) set(p, value.trim().toLowerCase()); return; }
        const m = /^(.*?)([\d.]+(?:px|em|rem|%|pt)|(?:calc|min|max|clamp)\((?:[^()]|\([^()]*\))*\)|xx-small|x-small|small|medium|large|x-large|xx-large|smaller|larger)(?:\s*\/\s*([^\s]+))?\s+(.+)$/i.exec(value.trim());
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
      case 'word-wrap': set('overflow-wrap', value.trim()); return;
      case 'list-style': {
        let type = 'disc', at = 'outside';
        for (const p of parts) if (/^(inside|outside)$/i.test(p)) at = p.toLowerCase(); else if (/^(url|[\w-]*gradient)\(/i.test(p)) note('JS_UI_CSS_UNSUPPORTED', 'list-style-image'); else type = p;
        set('list-style-type', type); set('list-style-position', at); return;
      }
      case 'columns': { set('column-count', 'auto'); set('column-width', 'auto'); for (const p of parts) if (p !== 'auto') set(/^\d+$/.test(p) ? 'column-count' : 'column-width', p); return; }
      case 'column-rule': { let w = 'medium', st = 'none', c = 'currentcolor'; for (const p of parts) if (/^(none|hidden|solid|dashed|dotted|double|groove|ridge|inset|outset)$/i.test(p)) st = p.toLowerCase(); else if (/^([\d.]+(px|em|rem)?|thin|medium|thick)$/i.test(p)) w = p; else c = p; set('column-rule-width', w); set('column-rule-style', st); set('column-rule-color', c); return; }
      case 'grid-gap': set('row-gap', parts[0]); set('column-gap', parts[1] ?? parts[0]); return;
      case 'overflow': set('overflow-x', parts[0]); set('overflow-y', parts[1] ?? parts[0]); return;
      case 'transition': {
        const l = {property: [], duration: [], 'timing-function': [], delay: []};
        for (const one of splitTop(value)) {
          const times = []; let name = 'all', ease = 'ease';
          for (const p of splitValues(one)) {
            if (/^[-+]?[\d.]+m?s$/i.test(p)) times.push(p); else if (EASE[p] || /^(step-start|step-end|(cubic-bezier|steps|linear)\()/i.test(p)) ease = p;
            else if (!/^(allow-discrete|normal)$/i.test(p)) name = p;
          }
          l.property.push(name); l.duration.push(times[0] ?? '0s'); l.delay.push(times[1] ?? '0s'); l['timing-function'].push(ease);
        }
        for (const k in l) set('transition-' + k, l[k].join(', '));
        return;
      }
      case 'animation': {
        const l = {name: [], duration: [], 'timing-function': [], delay: [], 'iteration-count': [], direction: [], 'fill-mode': [], 'play-state': []};
        for (const one of splitTop(value)) {
          const times = [], v = {};
          for (const p of splitValues(one)) {
            const q = p.toLowerCase();
            if (/^[-+]?[\d.]+m?s$/.test(q)) times.push(q); else if (!v.ease && (EASE[q] || /^(step-start|step-end|(cubic-bezier|steps|linear)\()/.test(q))) v.ease = q;
            else if (!v.count && /^([\d.]+|infinite)$/.test(q)) v.count = q; else if (!v.direction && /^(normal|reverse|alternate|alternate-reverse)$/.test(q)) v.direction = q;
            else if (!v.fill && /^(forwards|backwards|both)$/.test(q)) v.fill = q; else if (!v.state && /^(running|paused)$/.test(q)) v.state = q;
            else if (q !== 'none') v.name = p.replace(/^["']|["']$/g, '');
          }
          l.name.push(v.name ?? 'none'); l.duration.push(times[0] ?? '0s'); l.delay.push(times[1] ?? '0s'); l['timing-function'].push(v.ease ?? 'ease');
          l['iteration-count'].push(v.count ?? '1'); l.direction.push(v.direction ?? 'normal'); l['fill-mode'].push(v.fill ?? 'none'); l['play-state'].push(v.state ?? 'running');
        }
        for (const k in l) set('animation-' + k, l[k].join(', '));
        return;
      }
      case 'place-content': case 'place-items': case 'place-self': { const k = prop.slice(6); set('align-' + k, parts[0]); set('justify-' + k, parts[1] ?? parts[0]); return; }
      // Grid lines: one name stands for both ends of its area.
      case 'outline': {
        let w = 'medium', st = 'none', c = 'auto';
        for (const p of parts) if (/^(none|hidden|auto|solid|dashed|dotted|double|groove|ridge|inset|outset)$/i.test(p)) st = p.toLowerCase(); else if (/^([\d.]+(px|em|rem)?|thin|medium|thick)$/i.test(p)) w = p; else c = p;
        set('outline-width', w); set('outline-style', st); set('outline-color', c); return;
      }
      case 'grid-column': case 'grid-row': { const [a, b] = slashes(value); set(prop + '-start', a); set(prop + '-end', b ?? named(a)); return; }
      case 'grid-area': { const [a, b = named(a), c = named(a), d = named(b)] = slashes(value); set('grid-row-start', a); set('grid-column-start', b); set('grid-row-end', c); set('grid-column-end', d); return; }
      case 'grid-template': case 'grid': {
        const [rows, columns = 'none'] = slashes(value), flow = v => v.replace(/\bauto-flow\b/, '').replace(/\bdense\b/, '').trim() || 'auto', dense = /\bdense\b/.test(value) ? ' dense' : '';
        const l = {'template-rows': rows, 'template-columns': columns, 'template-areas': 'none'};
        if (prop === 'grid') Object.assign(l, {'auto-rows': 'auto', 'auto-columns': 'auto', 'auto-flow': 'row'});
        if (/\bauto-flow\b/.test(rows)) Object.assign(l, {'template-rows': 'none', 'auto-rows': flow(rows), 'auto-flow': 'row' + dense});
        else if (/\bauto-flow\b/.test(columns)) Object.assign(l, {'template-columns': 'none', 'auto-columns': flow(columns), 'auto-flow': 'column' + dense});
        else if (/["']/.test(rows)) { // "a b" 40px "c d": the areas with the size of each row
          const areas = [], sizes = []; let sized = true;
          for (const w of words(rows)) if (/^["']/.test(w)) { if (!sized) sizes.push('auto'); areas.push(w); sized = false; } else { sizes.push(w); if (w[0] !== '[') sized = true; }
          if (!sized) sizes.push('auto');
          l['template-areas'] = areas.join(' '); l['template-rows'] = sizes.join(' ');
        }
        for (const k in l) set('grid-' + k, l[k]);
        return;
      }
      default: set(prop, value);
    }
  }
  const splitValues = words;
  const named = v => /^-?\d|^span\b|^auto$/i.test(v.trim()) ? 'auto' : v;
  const UNITLESS = new Set(['opacity', 'flex-grow', 'flex-shrink', 'z-index', 'order', 'font-weight', 'column-count', ...SVG_UNITS]);
  const SHORT = new Set(['scroll-margin', 'scroll-padding', 'overscroll-behavior', 'list-style', 'columns', 'column-rule', 'border-radius', 'mask', 'outline', 'margin', 'padding', 'inset', 'border', 'border-top', 'border-right', 'border-bottom', 'border-left', 'border-width',
    'border-color', 'border-style', 'background', 'font', 'flex', 'flex-flow', 'gap', 'grid-gap', 'word-wrap', 'overflow', 'place-content', 'place-items', 'place-self', 'grid-column', 'grid-row', 'grid-area', 'grid-template', 'grid', 'transition', 'animation']);

  const classLists = new Map(); // a class attribute -> its names
  function classesOf(el) {
    const v = el.getAttribute('class'); if (!v) return [];
    let l = classLists.get(v); if (!l) { if (classLists.size > 2000) classLists.clear(); classLists.set(v, l = v.split(/\s+/)); } return l;
  }
  let restyle = null, rootSize = 16; // the root's font size, which a rem is
  const MATHS = /^(calc|min|max|clamp|abs|round|mod|rem|sqrt|pow|hypot|sin|cos|tan|sign)\(/i;
  // apart: {root}: an SVG file, a tree of its own where nothing moves; it gets its restyle.
  function computeStyles(allRules, only, apart) {
    const out = only ? styles : new Map();
    const active = {element: [], before: [], after: [], placeholder: [], selection: [], backdrop: [], marker: [], bar: [], 'bar:thumb': [], 'bar:track': [], 'bar:corner': [], 'bar:hover': [], 'bar:active': []}, wasRoot = rootSize; if (apart) rootSize = 16;
    for (const r of allRules) if (!r.media || matchMedia(r.media)) active[r.pseudo ?? 'element'].push(r);
    if (active.bar.length) { active['bar:hover'].unshift(...active['bar:thumb']); active['bar:active'].unshift(...active['bar:hover']); }
    const byTag = new Map(), rulesFor = tag => { let l = byTag.get(tag); if (!l) byTag.set(tag, l = active.element.filter(r => !r.tag || r.tag === tag)); return l; };
    const root = {color: [0, 0, 0, 1], 'font-size': 16, 'font-weight': 400, 'line-height': 'normal', 'white-space': 'normal', 'text-align': 'start', direction: 'ltr', tongue: 0,
      visibility: 'visible', 'list-style-type': 'disc', 'list-style-position': 'outside', unsized: true, 'pointer-events': 'auto', 'letter-spacing': 'normal', 'accent-color': 'auto', 'text-shadow': 'none', vars: {}, 'font-style': 'normal', 'text-transform': 'none'};
    // el: an element, or one of its pseudo-elements (pseudoOf), whose rules match the element (null when there are none).
    // still: for a copy of the element (<use>), which has no transitions of its own.
    const cascade = (el, parent, kind, host, still) => {
      const decls = [], id = host.id, classes = classesOf(host);
      for (const r of kind ? active[kind] : rulesFor(host.localName)) if ((!r.id || r.id === id) && (!r.cls || classes.includes(r.cls)) && r.match(host)) for (const d of r.decls) decls.push({d, imp: d.important ? 1 : 0, origin: r.origin, spec: r.spec, order: r.order});
      if (el._svg) for (const d of presented(el)) decls.push({d, imp: 0, origin: 1, spec: [-1, 0, 0], order: 0});
      if (kind && !decls.length) return null;
      const dir = kind ? null : el.getAttribute('dir')?.toLowerCase(); if (dir === 'ltr' || dir === 'rtl' || dir === 'auto') decls.push({d: {prop: 'direction', value: dir === 'auto' ? directionIn(el.value ?? el.textContent ?? '') : dir}, imp: 0, origin: 0, spec: [0, 1, 0], order: 0});
      let k = 1e9; if (!kind) for (const d of inlineDecls(el)) decls.push({d, imp: d.important ? 1 : 0, origin: 2, spec: [0, 0, 0], order: k++});
      decls.sort((a, b) => a.imp - b.imp || (a.imp ? b.origin - a.origin : a.origin - b.origin) || a.spec[0] - b.spec[0] || a.spec[1] - b.spec[1] || a.spec[2] - b.spec[2] || a.order - b.order);
      let way = parent.direction; for (const {d} of decls) if (d.prop === 'direction' && /^(ltr|rtl|inherit|initial)$/.test(d.value)) way = d.value === 'inherit' ? parent.direction : d.value === 'rtl' ? 'rtl' : 'ltr';
      const spec = {}, vars = {...parent.vars}; let fixed = null; // the !important properties: no animation changes them
      for (const {d} of decls) if (d.prop.startsWith('--')) vars[d.prop] = d.value;
      for (const {d} of decls) {
        if (d.prop.startsWith('--')) continue;
        let value = d.value;
        if (value.includes('var(')) { value = substitute(value, vars); if (value == null) { note('JS_UI_CSS_UNSUPPORTED', d.prop + ': ' + d.value + ' (an undefined var())'); continue; } }
        if (value.includes('env(')) value = surround(value);
        const set = (p, v) => { spec[p] = v; if (d.important) (fixed ??= new Set()).add(p); };
        const l = LOGICAL[d.prop];
        if (l) { const v = l.length > 1 && !WHOLE.has(d.prop) ? splitValues(value) : [value]; l.forEach((p, i) => { if (way === 'rtl' && !/block|size|page|gap|overflow/.test(d.prop)) p = turned(p); const one = v[i] ?? v[0]; if (SHORT.has(p)) expand(p, one, set); else set(p, one); }); }
        else if (SHORT.has(d.prop)) expand(d.prop, value, set); else set(d.prop, UNITLESS.has(d.prop) && MATHS.test(value) ? String(math(value, null, 16) ?? value) : value);
      }
      const s = {el, vars, tongue: !kind && el.hasAttribute('lang') ? tongueOf(langOf(el)) : parent.tongue};
      for (const p of INHERITED) s[p] = parent[p];
      s.display = 'inline';
      for (const [p, v0] of Object.entries(spec)) {
        let v = v0.trim();
        if (v === 'inherit') { s[p] = parent[p]; continue; }
        if (p === 'direction') { s[p] = way; continue; }
        if (v === 'initial' || v === 'unset' || v === 'revert') { if (INHERITED.has(p) && v !== 'initial') s[p] = parent[p]; else delete s[p]; if (p === 'display') s.display = 'inline'; continue; }
        if (!SUPPORTED.has(p)) { if (!QUIET.has(p) && !p.startsWith('-webkit-scrollbar')) note('JS_UI_CSS_UNSUPPORTED', p); continue; }
        s[p] = v;
      }
      // The width and height attributes of <img> are its size where no rule gives one.
      if (el.localName === 'img' || el.localName === 'video') for (const p of ['width', 'height']) if (s[p] == null) { const v = /^\s*([\d.]+)(%?)/.exec(el.getAttribute(p) ?? ''); if (v) s[p] = v[1] + (v[2] || 'px'); }
      { const x = s['overflow-x'] ?? 'visible', y = s['overflow-y'] ?? 'visible', free = v => v === 'visible' || v === 'clip', to = v => v === 'clip' ? 'hidden' : 'auto'; if (free(x) !== free(y)) { if (free(x)) s['overflow-x'] = to(x); else s['overflow-y'] = to(y); } }
      if (TABLED.has(el.localName)) {
        const v = /^\s*([\d.]+)(%?)/.exec(el.getAttribute('width') ?? ''); if (v && s.width == null) s.width = v[1] + (v[2] || 'px');
        for (const a of ['border', 'cellpadding', 'cellspacing', 'bgcolor', 'align', 'valign']) if (el.hasAttribute(a)) note('JS_UI_ELEMENT_UNSUPPORTED', '<' + el.localName + ' ' + a + '> (not applied: use CSS)');
      }
      if (s['text-align'] === '-internal-center') s['text-align'] = parent['text-align'] == null || parent['text-align'] === 'start' ? 'center' : parent['text-align'];
      // Resolved here: font size (others resolve against their containing block during layout).
      if (el === document.documentElement && !kind) rootSize = 16; s.inert = !!parent.inert || !kind && el.hasAttribute('inert');
      s.unsized = !!parent.unsized && (spec['font-size'] == null || el === document.documentElement && !decls.some(({d, origin}) => origin && /^font(-size)?$/.test(d.prop)));
      s['font-size'] = fontSize(spec['font-size'] && spec['font-size'] !== 'inherit' ? spec['font-size'] : null, parent['font-size']);
      { const mono = v => /^\s*monospace\s*$/i.test(v ?? ''), was = mono(parent['font-family']), is = mono(s['font-family']); if (s.unsized && was !== is) s['font-size'] *= is ? 13 / 16 : 16 / 13; } // a browser's own size of that family
      if (el === document.documentElement && !kind) rootSize = s['font-size'];
      if (typeof s.color === 'string') s.color = color(s.color, parent.color) || parent.color;
      s['font-weight'] = weight(s['font-weight'], parent['font-weight']);
      if (typeof s['letter-spacing'] === 'string' && s['letter-spacing'] !== 'normal') s['letter-spacing'] = spacing(s['letter-spacing'], s['font-size']);
      if (kind && kind !== 'backdrop' && kind !== 'marker' && !kind.startsWith('bar')) { const t = contentOf(s.content, host); el.childNodes = t ? [{nodeType: 3, data: t}] : []; if (t == null) s.display = 'none'; }
      if (s['font-style'] && s['font-style'] !== 'normal' && !ownFont(s, ' ')) note('JS_UI_CSS_UNSUPPORTED', 'font-style: ' + s['font-style'] + ' (drawn upright)');
      s.gone = !!parent.gone || s.display === 'none';
      if (!kind && (el.localName === 'button' || el.localName === 'select' || isField(el))) s.native = !decls.some(({d, origin}) => origin && /^(border|background)/.test(d.prop)); // Chrome draws its own box until the page styles it
      if (!kind && isField(el)) {
        if (el.hasAttribute('placeholder')) s.hint = cascade(pseudoOf(el, 'placeholder'), s, 'placeholder', el, true);
        s.picked = active.selection.length ? cascade(pseudoOf(el, 'selection'), s, 'selection', el, true) : null;
      }
      if (still) return s;
      move(el, s, styles?.get(el));
      animate(el, s, styles?.get(el), parent, fixed);
      if (scripted.any() && !s.gone) for (const {rule, part} of scripted.parts(el)) apply(rule, part, null, s, parent, fixed);
      out.set(el, s);
      return s;
    };
    if (apart) {
      const still = (el, parent) => { const s = cascade(el, parent, null, el, true); out.set(el, s); for (const c of el.children) still(c, s); };
      apart.restyle = (el, parent) => cascade(el, parent, null, el, true); still(apart.root, root); rootSize = wasRoot; return out;
    }
    restyle = (el, parent) => cascade(el, parent, null, el, true);
    const shownBefore = el => { const old = styles?.get(el); return !!old && !old.gone; };
    const visit = (el, parent) => {
      const s = cascade(el, parent, null, el);
      if (active.before.length || active.after.length || shownPseudo) for (const kind of ['before', 'after']) if (active[kind].length || pseudos.has(el)) { const p = pseudoOf(el, kind); if (cascade(p, s, kind, el)) shownPseudo = true; else out.delete(p); }
      if (el.localName === 'dialog' && document._top.includes(el)) s.back = cascade(pseudoOf(el, 'backdrop'), s, 'backdrop', el);
      if (active.bar.length && /auto|scroll/.test(s['overflow-x'] + s['overflow-y'])) { const part = k => cascade(pseudoOf(el, k), s, k, el, true); s.bars = {bar: part('bar'), track: part('bar:track'), thumb: part('bar:thumb'), hover: part('bar:hover'), held: part('bar:active'), corner: part('bar:corner')}; }
      if (active.marker.length && s.display === 'list-item') s.mark = cascade(pseudoOf(el, 'marker'), s, 'marker', el, true);
      // What is in a hidden box has no boxes and nothing that moves: it gets its styles when it is asked for (styleOf) or shown.
      // The first time it is hidden its transitions and animations still have to end.
      if (!only && (!s.gone || shownBefore(el))) for (const c of el.children) visit(c, s);
      return s;
    };
    if (only) { let s = root; for (const el of only) s = visit(el, s); } else visit(document.documentElement, root);
    return out;
  }

  // ---------- pseudo-elements ----------
  // ::before and ::after are boxes without an element: this stands for it wherever a box needs one, the same from frame to frame.
  let shownPseudo = false; // whether the page ever had one
  const pseudos = new WeakMap(); // element -> {before, after}
  function pseudoOf(host, pseudo) {
    let p = pseudos.get(host); if (!p) pseudos.set(host, p = {});
    return p[pseudo] ??= {pseudo, host, localName: '::' + pseudo, nodeType: 1, parentElement: host, parentNode: host, childNodes: [], getAttribute: () => null, hasAttribute: () => false};
  }
  // The text of `content`, or null when it makes no box.
  function contentOf(v, host) {
    if (!v || v === 'none' || v === 'normal') return null;
    let t = '';
    for (const w of words(v)) {
      if (w === '/') break; // the words after it are for screen readers
      const a = /^attr\(\s*([\w-]+)\s*\)$/i.exec(w);
      if (a) t += host.getAttribute(a[1]) ?? '';
      else if (/^["']/.test(w)) t += w.slice(1, -1).replace(/\\(?:([0-9a-f]{1,6})\s?|(\n)|([\s\S]))/gi, (m, hex, line, c) => hex ? String.fromCodePoint(Math.min(parseInt(hex, 16), 0x10ffff) || 0xfffd) : line ? '' : c);
      else note('JS_UI_CSS_UNSUPPORTED', 'content: ' + w.slice(0, 40) + ' (left out)');
    }
    return t;
  }

  // ---------- transitions ----------
  // Style changes are seen once per frame, and where a page asks for a box or a computed style in between (flush), as in a
  // browser: 'opacity = 0; el.offsetWidth; opacity = 1' fades in. s.target holds the values the moving properties go to.
  const moving = new WeakMap(); // element -> property -> {from, to, start, duration, ease, adjusted, factor}
  const parsedTransitions = new Map(), ended = [];
  let now = 0;
  const seconds = t => /ms$/i.test(t) ? parseFloat(t) : parseFloat(t) * 1000;
  function transitionsOf(s) {
    const d = s['transition-duration']; if (!d) return null;
    const key = [s['transition-property'], d, s['transition-timing-function'], s['transition-delay']].join('|');
    let r = parsedTransitions.get(key);
    if (r === undefined) {
      const list = (p, x) => splitTop(s['transition-' + p] ?? x), names = list('property', 'all'), durations = list('duration', '0s'), eases = list('timing-function', 'ease'), delays = list('delay', '0s');
      r = new Map();
      names.forEach((name, i) => {
        const c = {duration: Math.max(0, seconds(durations[i % durations.length])) || 0, delay: seconds(delays[i % delays.length]) || 0, ease: easing(eases[i % eases.length])};
        for (const p of GROUPS[name] || [name]) c.duration + c.delay > 0 ? r.set(p, c) : r.delete(p);
      });
      if (!r.size) r = null;
      parsedTransitions.set(key, r);
    }
    return r;
  }
  function easing(v, strict) {
    v = v.trim().toLowerCase(); if (v === 'linear') return x => x;
    let b = EASE[v]; const m = /^(cubic-bezier|steps)\((.*)\)$/.exec(v), a = m ? m[2].split(',').map(x => x.trim()) : [];
    if (m && m[1] === 'cubic-bezier') b = a.map(Number);
    if (b && b.length === 4 && b.every(Number.isFinite)) {
      const at = (p, q, t) => ((1 - 3 * q + 3 * p) * t + 3 * q - 6 * p) * t * t + 3 * p * t;
      return x => { if (x <= 0) return 0; if (x >= 1) return 1; let lo = 0, hi = 1; for (let k = 0; k < 40; k++) { const t = (lo + hi) / 2; at(b[0], b[2], t) < x ? lo = t : hi = t; } return at(b[1], b[3], (lo + hi) / 2); };
    }
    if (v === 'step-start' || v === 'step-end' || m) {
      const n = m ? parseInt(a[0]) || 1 : 1, side = v === 'step-start' ? 'start' : a[1] || 'end', start = side === 'start' || side === 'jump-start' || side === 'jump-both';
      const jumps = side === 'jump-none' ? Math.max(1, n - 1) : side === 'jump-both' ? n + 1 : n;
      return x => x >= 1 ? 1 : Math.min(1, Math.max(0, (Math.floor(x * n + 1e-9) + (start ? 1 : 0)) / jumps));
    }
    if (strict) return null;
    note('JS_UI_CSS_UNSUPPORTED', 'the easing ' + v + ' (drawn as ease)'); return easing('ease');
  }
  const plain = (p, v, s) => { if (COLORS.includes(p)) { const c = color(v, s.color); return c ? css(c) : String(v); } v = String(v); return /^[-+]?0*\.?0*(px)?$/.test(v) && /0/.test(v) ? '0' : v; };
  const eq = (p, a, b, s) => a === b || plain(p, a, s) === plain(p, b, s); // 0 is 0px, #fff is white
  // The value between a and b, or undefined when the property has none there (auto, a different kind of shadow).
  function between(p, a, b, t, s) {
    const mix = (x, y) => x + (y - x) * t;
    if (TRANSFORMS.includes(p)) return betweenTransforms(p, a, b, t, s);
    if (p === 'visibility') return a === b ? a : a === 'visible' || b === 'visible' ? (t <= 0 ? a : t >= 1 ? b : 'visible') : undefined;
    if (COLORS.includes(p)) { const c = mixColor(color(a, s.color), color(b, s.color), t); return c && (p === 'color' ? c : css(c)); }
    if (p === 'box-shadow' || p === 'text-shadow') {
      const x = shadows(a, s), y = shadows(b, s), n = Math.max(x.length, y.length), out = [];
      for (let k = 0; k < n; k++) {
        const none = o => ({x: 0, y: 0, blur: 0, spread: 0, color: [0, 0, 0, 0], inset: o.inset}), f = x[k] ?? none(y[k]), g = y[k] ?? none(x[k]);
        if (f.inset !== g.inset) return undefined;
        out.push(`${mix(f.x, g.x)}px ${mix(f.y, g.y)}px ${Math.max(0, mix(f.blur, g.blur))}px${p === 'box-shadow' ? ` ${mix(f.spread, g.spread)}px` : ''} ${css(mixColor(f.color, g.color, t))}${f.inset ? ' inset' : ''}`);
      }
      return out.join(', ') || 'none';
    }
    if (p === 'filter' || p === 'backdrop-filter') return betweenFilters(a, b, t, s);
    if (p === 'clip-path') return clips.between(a, b, t, s);
    if (RADII.includes(p) && (/^[^(]*\s/.test(a) || /^[^(]*\s/.test(b))) { const [x, y = x] = splitValues(a), [u, v = u] = splitValues(b); return betweenLengths(x, u, t, s) + ' ' + betweenLengths(y, v, t, s); }
    if (p === 'letter-spacing') return mix(+a || 0, +b || 0) || 'normal';
    if (typeof a === 'number' && typeof b === 'number') return Math.max(1, mix(a, b)); // font-size
    if (LAYERED.includes(p)) {
      const read = v => splitTop(v).map(p.endsWith('position') ? placeOf : sizeOf), x = read(a), y = read(b);
      if (x.length !== y.length || p.endsWith('size') && [...x, ...y].flat().some(v => /^(auto|cover|contain)$/.test(v))) return undefined;
      return x.map((v, k) => v.map((c, i) => betweenLengths(c, y[k][i], t, s)).join(' ')).join(', ');
    }
    const m = /^(-?[\d.]+)([a-z%]*)$/i.exec(a), n = /^(-?[\d.]+)([a-z%]*)$/i.exec(b);
    if (p === 'stroke-dasharray') { const x = splitValues(String(a).replace(/,/g, ' ')), y = splitValues(String(b).replace(/,/g, ' ')); if (a === 'none' || b === 'none' || !x.length || !y.length) return undefined; const n = x.length * y.length; return Array.from({length: x.length === y.length ? x.length : n}, (_, k) => betweenLengths(x[k % x.length], y[k % y.length], t, s)).join(' '); }
    if (p === 'opacity' || SVG_UNITS.includes(p) || p.startsWith('flex-g') || p.startsWith('flex-s')) return m && n && !m[2] && !n[2] ? String(mix(+m[1], +n[1])) : undefined;
    const floor = LENGTHS.indexOf(p) < 6 || p.startsWith('padding') || p.startsWith('border') || p === 'stroke-width' || /^r[xy]?$/.test(p) ? 0 : -Infinity;
    if (m && n && (m[2] === n[2] || !+m[1] || !+n[1]) && !(p === 'line-height' && m[2] !== n[2])) return Math.max(floor, mix(+m[1], +n[1])) + (+n[1] ? n[2] : m[2]);
    if (p === 'line-height' || [a, b].some(v => !/^((?:calc|min|max|clamp)\(|-?[\d.]+[a-z%]*$|thin$|medium$|thick$)/.test(v))) return undefined;
    const part = v => /%/.test(v) ? v.replace(/^calc/, '') : String(len(v, 0, s['font-size'])); // only % waits for the box
    return `calc((${part(a)}) * ${(1 - t).toFixed(6)} + (${part(b)}) * ${t.toFixed(6)})`;
  }
  const css = c => `rgba(${c[0]}, ${c[1]}, ${c[2]}, ${(+c[3]).toFixed(5)})`;
  function mixColor(a, b, t) {
    if (!a || !b) return undefined;
    const alpha = a[3] + (b[3] - a[3]) * t;
    return [...[0, 1, 2].map(k => alpha > 0 ? Math.max(0, Math.min(255, (a[k] * a[3] * (1 - t) + b[k] * b[3] * t) / alpha)) : 0), Math.max(0, Math.min(1, alpha))];
  }
  const progress = r => r.duration > 0 ? Math.max(0, Math.min(1, (now - r.start) / r.duration)) : now >= r.start ? 1 : 0;
  const done = (el, type, property, r) => ended.push([el, type, property, (type === 'transitionrun' || type === 'transitionstart' ? 0 : Math.max(0, Math.min(r.duration, now - r.start))) / 1000]);
  function move(el, s, old) {
    const list = transitionsOf(s); let runs = moving.get(el);
    if (!list && !runs) return;
    // An element that was not shown has nothing to start from.
    if (s.gone || !old || old.gone) { if (runs) { for (const [p, r] of runs) done(el, 'transitioncancel', p, r); moving.delete(el); } return; }
    const value = (x, p) => x.target?.[p] ?? x[p] ?? INITIAL[p];
    for (const p of new Set([...(list ? list.keys() : []), ...(runs ? runs.keys() : [])])) {
      if (!MOVING.includes(p)) continue;
      const run = runs?.get(p), to = value(s, p), before = run ? run.to : value(old, p);
      if (to == null || before == null || eq(p, before, to, s)) { if (run && !list?.has(p)) { runs.delete(p); done(el, 'transitioncancel', p, run); } continue; }
      const from = run ? between(p, run.from, run.to, run.ease(progress(run)), s) : before;
      const c = list?.get(p);
      if (run) { runs.delete(p); done(el, 'transitioncancel', p, run); }
      if (!c || from === undefined || eq(p, from, to, s) || between(p, from, to, .5, s) === undefined) continue;
      const next = {from, to, start: now + c.delay, duration: c.duration, ease: c.ease, adjusted: from, factor: 1};
      if (run && eq(p, run.adjusted, to, s)) { // turned back half way: only as long as it had come
        next.factor = Math.max(0, Math.min(1, run.ease(progress(run)) * run.factor + 1 - run.factor)); next.adjusted = run.to;
        next.duration *= next.factor; next.start = now + (c.delay < 0 ? c.delay * next.factor : c.delay);
      }
      if (!runs) moving.set(el, runs = new Map());
      runs.set(p, next); done(el, 'transitionrun', p, next);
    }
    if (!runs) return;
    const shown = {};
    for (const [p, r] of runs) {
      if (now >= r.start && !r.started) { r.started = true; done(el, 'transitionstart', p, r); }
      const t = progress(r);
      if (t >= 1) { runs.delete(p); done(el, 'transitionend', p, r); continue; }
      shown[p] = between(p, r.from, r.to, r.ease(t), s);
    }
    s.target = {};
    for (const p in shown) if (shown[p] !== undefined) { s.target[p] = value(s, p); s[p] = shown[p]; }
    if (!runs.size) moving.delete(el); else restless = true;
  }
  // The boxes are those of the last layout; one for another window size, or none yet, is made first.
  // light: for the game's canvas, whose size a page asks for in every frame: no layout after a change of the page (it is a frame late).
  function flush(el, light) {
    if (!laying && (laid[0] !== win.innerWidth || laid[1] !== win.innerHeight || !light && (laid[2] !== tree.version || rolled))) { hits = layout().hits; if (styles.has(el)) return; }
    const all = rules();
    if (styles?.has(el) && !sheetMoves && !scripted.any() && !el.style?.transition && !el.style?.animation && !el.style?.animationName && !/transition|animation/.test(el.getAttribute?.('style') ?? '')) return;
    const line = []; for (let n = el; n && n.nodeType === 1; n = n.parentNode) line.unshift(n);
    if (line[0] !== document.documentElement) return;
    styles ??= new Map();
    computeStyles(all, line);
  }

  // ---------- animations ----------
  // @keyframes over the cascaded values (s.target keeps those, so a transition does not see the animation).
  const animating = new WeakMap(); // element -> name#n -> {start, held, index, ended}
  const parsedAnimations = new Map();
  function animationsOf(s) {
    const v = p => s['animation-' + p], name = v('name'); if (!name || name === 'none') return null;
    const key = [name, v('duration'), v('timing-function'), v('delay'), v('iteration-count'), v('direction'), v('fill-mode'), v('play-state')].join('|');
    let r = parsedAnimations.get(key);
    if (!r) {
      const list = (p, x) => splitTop(v(p) ?? x), names = list('name'), at = (l, i) => l[i % l.length];
      const d = list('duration', '0s'), e = list('timing-function', 'ease'), w = list('delay', '0s'), n = list('iteration-count', '1'), o = list('direction', 'normal'), f = list('fill-mode', 'none'), q = list('play-state', 'running');
      r = names.map((x, i) => ({name: x.replace(/^["']|["']$/g, ''), key: x + '#' + names.slice(0, i).filter(y => y === x).length, duration: Math.max(0, seconds(at(d, i))) || 0, delay: seconds(at(w, i)) || 0, ease: easing(at(e, i)),
        count: at(n, i) === 'infinite' ? Infinity : Math.max(0, parseFloat(at(n, i))) || 0, direction: at(o, i), fill: at(f, i), paused: at(q, i) === 'paused'})).filter(x => x.name !== 'none');
      parsedAnimations.set(key, r);
    }
    return r;
  }
  // env(): the window has no notch, so its insets are 0; any other name has only its fallback.
  const surround = value => value.replace(/\benv\(\s*([\w-]+)[^,()]*(?:,((?:[^()]|\([^()]*\))*))?\)/gi, (_, name, or) => /^(safe-area|titlebar-area|keyboard)-inset-/i.test(name) ? '0px' : or?.trim() ?? '');
  // property -> [{offset, value, ease}] of one @keyframes, for this element (var(), em and currentcolor are its own).
  function tracks(k, s, parent) {
    if (k.tracks) return k.tracks;
    const out = new Map(); let own = false;
    for (const f of k.frames) for (const d of f.decls) {
      let value = d.value; if (value.includes('var(')) { own = true; value = substitute(value, s.vars); if (value == null) continue; } if (value.includes('env(')) value = surround(value);
      const set = (p, v) => {
        if (!SUPPORTED.has(p)) { if (!QUIET.has(p)) note('JS_UI_CSS_UNSUPPORTED', p); return; }
        if (v === 'inherit' || v === 'unset' && INHERITED.has(p)) { own = true; v = parent[p]; } else if (v === 'initial' || v === 'unset') v = INITIAL[p];
        else if (p === 'color') { if (/currentcolor/i.test(v)) own = true; v = color(v, parent.color); } else if (p === 'font-size') { own = true; v = fontSize(v, parent['font-size']); } else if (p === 'letter-spacing') { own = true; v = spacing(v, s['font-size']); } else if (p === 'font-weight') { own = true; v = weight(v, parent['font-weight']); }
        if (v == null) return;
        let l = out.get(p); if (!l) out.set(p, l = []);
        if (l.at(-1)?.offset === f.offset && (!k.scripted || l.at(-1).frame === f)) l.pop();
        l.push({offset: f.offset, value: v, ease: f.ease, frame: f});
      };
      if (SHORT.has(d.prop)) expand(d.prop, value, set); else set(d.prop, value);
    }
    if (!own) k.tracks = out;
    return out;
  }
  const heard = (el, type, name, ms) => ended.push([el, type, name, ms / 1000]);
  function animate(el, s, old, parent, fixed) {
    const list = s.gone ? null : animationsOf(s); let runs = animating.get(el);
    if (!list && !runs) return;
    const stop = (r, key) => { if (!r.ended && r.index >= 0) heard(el, 'animationcancel', r.name, Math.max(0, (r.held ?? now - r.start) - r.delay)); runs.delete(key); };
    if (runs) for (const [key, r] of runs) if (!list?.some(a => a.key === key) || !old || old.gone) stop(r, key);
    if (!list) { animating.delete(el); return; }
    for (const a of list) {
      if (!a.paused && !runs?.get(a.key)?.ended) restless = true;
      const k = keyframes.get(a.name)?.findLast(x => !x.media || matchMedia(x.media)); if (!k) continue;
      if (!runs) animating.set(el, runs = new Map());
      let r = runs.get(a.key); if (!r) runs.set(a.key, r = {name: a.name, start: now, held: null, index: -1, ended: false});
      r.delay = a.delay;
      if (a.paused) r.held ??= now - r.start; else if (r.held !== null) { r.start = now - r.held; r.held = null; }
      const time = (r.held ?? now - r.start) - a.delay, whole = a.duration > 0 && a.count > 0 ? a.duration * a.count : 0, over = time >= whole;
      if (time >= 0 && r.index < 0) { r.index = 0; heard(el, 'animationstart', a.name, Math.min(Math.max(0, -a.delay), whole)); }
      if (over && time >= 0 && !r.ended) { r.ended = true; heard(el, 'animationend', a.name, whole); } else if (!over) r.ended = false;
      const fill = a.fill === 'both' || a.fill === (time < 0 ? 'backwards' : 'forwards');
      if ((time < 0 || over) && !fill) continue;
      let at = time < 0 ? 0 : over ? a.count : time / a.duration, index = Math.floor(at), part = at - index;
      if (over && time >= 0 && part === 0 && index > 0) { index--; part = 1; }
      if (time >= 0 && !over && index > r.index) { r.index = index; heard(el, 'animationiteration', a.name, index * a.duration); }
      if (a.direction === 'reverse' || a.direction === (index % 2 ? 'alternate' : 'alternate-reverse')) part = 1 - part;
      apply(k, part, a.ease, s, parent, fixed);
    }
  }
  // The keyframes k at part (0 to 1, or beyond with an easing that overshoots) over the styles s; ease: between keyframes that name none.
  function apply(k, part, ease, s, parent, fixed) {
    for (const [p, frames] of tracks(k, s, parent)) {
      if (fixed?.has(p)) continue;
      const base = s[p] ?? INITIAL[p], l = [...frames];
      if (l[0].offset > 0) l.unshift({offset: 0, value: base}); if (l.at(-1).offset < 1) l.push({offset: 1, value: base});
      let j = 1; while (j < l.length - 1 && l[j].offset <= part) j++;
      const x = l[j - 1], y = l[j] ?? x, t = y.offset > x.offset ? (part - x.offset) / (y.offset - x.offset) : 1, by = x.ease ? easing(x.ease) : ease, f = by && t >= 0 && t <= 1 ? by(t) : t;
      let v = f === 0 ? x.value : f === 1 ? y.value : x.value == null || y.value == null || !MOVING.includes(p) ? undefined : between(p, x.value, y.value, f, s);
      if (v === undefined) v = f < .5 ? x.value : y.value;
      s.target ??= {}; if (!(p in s.target)) s.target[p] = base;
      if (v == null) delete s[p]; else s[p] = v;
    }
  }
  // Animations made by scripts (animate.js), over those of the page's rules.
  const scripted = animations({now: () => now, easing: v => easing(v, true), note: what => note('JS_UI_CSS_UNSUPPORTED', what), short: p => SHORT.has(p) ? 1 : 0,
    pseudo: (el, name) => { const kind = /^::?(before|after)$/i.exec(name)?.[1].toLowerCase(); if (!kind) throw new DOMException(`animate: the pseudo-element '${name}'`, 'SyntaxError'); return pseudoOf(el, kind); },
    pseudosOf: el => Object.values(pseudos.get(el) ?? {}),
    commit(el, props) { const c = win.getComputedStyle(el); for (const p of props) if (SHORT.has(p) && p !== 'border-radius') note('JS_UI_CSS_UNSUPPORTED', 'commitStyles() of ' + p); else el.style.setProperty(p, c.getPropertyValue(p)); }}, Object.getPrototypeOf(Element));
  Element.prototype.animate = function (frames, options) { return scripted.animate(this, frames, options); };
  Element.prototype.getAnimations = function (o) { return [this, ...(o?.subtree ? this._walk() : [])].flatMap(e => [...scripted.listed(e), ...(o?.subtree ? Object.values(pseudos.get(e) ?? {}).flatMap(scripted.listed) : [])]); };
  document.getAnimations = () => document.documentElement.getAnimations({subtree: true});
  document.timeline = {get currentTime() { return now; }};
  win.Animation = scripted.Animation; win.KeyframeEffect = scripted.KeyframeEffect;

  // ---------- transforms ----------
  // A 2D matrix [a, b, c, d, e, f] as in CSS. A list of functions is kept as text; Mix is what lies between two lists that
  // do not match (their matrices need the size of the box, which is not known yet).
  const mul = (m, n) => [m[0] * n[0] + m[2] * n[1], m[1] * n[0] + m[3] * n[1], m[0] * n[2] + m[2] * n[3], m[1] * n[2] + m[3] * n[3], m[0] * n[4] + m[2] * n[5] + m[4], m[1] * n[4] + m[3] * n[5] + m[5]];
  const on = (m, x, y) => m ? [m[0] * x + m[2] * y + m[4], m[1] * x + m[3] * y + m[5]] : [x, y];
  const back = (m, x, y) => { if (!m) return [x, y]; const d = m[0] * m[3] - m[1] * m[2]; x -= m[4]; y -= m[5]; return d ? [(m[3] * x - m[2] * y) / d, (m[0] * y - m[1] * x) / d] : [NaN, NaN]; };
  const bounds = (m, x, y, w, h) => { const p = [on(m, x, y), on(m, x + w, y), on(m, x, y + h), on(m, x + w, y + h)], xs = p.map(q => q[0]), ys = p.map(q => q[1]), l = Math.min(...xs), t = Math.min(...ys); return [l, t, Math.max(...xs) - l, Math.max(...ys) - t]; };
  class Mix { constructor(a, b, t) { this.a = a; this.b = b; this.t = t; } toString() { return `mix(${this.a}; ${this.b}; ${this.t})`; } }
  const num = v => String(+(+v).toFixed(6)), RAD = Math.PI / 180;
  const parsedTransforms = new Map();
  function functions(v) {
    if (!v || v === 'none') return [];
    let r = parsedTransforms.get(v); if (r) return r;
    if (parsedTransforms.size > 2000) parsedTransforms.clear();
    r = [];
    const deg = x => { const n = parseFloat(x); return /grad$/i.test(x) ? n * .9 : /rad$/i.test(x) ? n / RAD : /turn$/i.test(x) ? n * 360 : n; }, factor = x => /%$/.test(x) ? parseFloat(x) / 100 : parseFloat(x);
    for (const one of splitValues(v.replace(/\)(?=[a-z])/gi, ') '))) {
      const m = /^([a-z\d]+)\(([\s\S]*)\)$/i.exec(one), f = m?.[1].toLowerCase(), a = m ? splitTop(m[2]) : [];
      const add = (name, args) => { if (args.every(x => typeof x === 'string' || Number.isFinite(x))) r.push({f: name, a: args}); else note('JS_UI_CSS_UNSUPPORTED', 'the transform ' + one); };
      switch (f) {
        case 'translate': case 'translate3d': add('translate', [a[0], a[1] ?? '0px']); break;
        case 'translatex': add('translate', [a[0], '0px']); break; case 'translatey': add('translate', ['0px', a[0]]); break; case 'translatez': add('translate', ['0px', '0px']); break;
        case 'scale': add('scale', [factor(a[0]), factor(a[1] ?? a[0])]); break; case 'scale3d': add('scale', [factor(a[0]), factor(a[1])]); break;
        case 'scalex': add('scale', [factor(a[0]), 1]); break; case 'scaley': add('scale', [1, factor(a[0])]); break; case 'scalez': break;
        case 'rotate': case 'rotatez': add('rotate', [deg(a[0])]); break;
        case 'rotatex': case 'rotatey': add(f === 'rotatex' ? 'rotateX' : 'rotateY', [deg(a[0])]); break;
        case 'skew': add('skew', [deg(a[0]), deg(a[1] ?? '0')]); break; case 'skewx': add('skew', [deg(a[0]), 0]); break; case 'skewy': add('skew', [0, deg(a[0])]); break;
        case 'matrix': add('matrix', a.map(Number)); break; case 'matrix3d': add('matrix', [0, 1, 4, 5, 12, 13].map(k => Number(a[k]))); break;
        case 'perspective': note('JS_UI_CSS_UNSUPPORTED', 'perspective (drawn without it)'); break;
        default: note('JS_UI_CSS_UNSUPPORTED', 'the transform ' + one);
      }
    }
    parsedTransforms.set(v, r); return r;
  }
  function matrixOf(v, w, h, fs) {
    if (v instanceof Mix) return mixMatrix(matrixOf(v.a, w, h, fs), matrixOf(v.b, w, h, fs), v.t);
    let m = [1, 0, 0, 1, 0, 0];
    for (const {f, a} of functions(v)) {
      const c = Math.cos(a[0] * RAD), q = Math.sin(a[0] * RAD);
      m = mul(m, f === 'translate' ? [1, 0, 0, 1, len(a[0], w, fs) ?? 0, len(a[1], h, fs) ?? 0] : f === 'scale' ? [a[0], 0, 0, a[1], 0, 0] : f === 'rotate' ? [c, q, -q, c, 0, 0]
        : f === 'rotateX' ? [1, 0, 0, c, 0, 0] : f === 'rotateY' ? [c, 0, 0, 1, 0, 0] : f === 'skew' ? [1, Math.tan(a[1] * RAD), Math.tan(a[0] * RAD), 1, 0, 0] : a);
    }
    return m;
  }
  // CSS's way between two matrices: move, turn, skew and scale each on its own.
  function mixMatrix(m, n, t) {
    const parts = k => {
      let [a, b, c, d, e, f] = k, x = Math.hypot(a, b), turn = Math.atan2(b, a);
      if (a * d - b * c < 0 && a < d) { x = -x; turn += turn > 0 ? -Math.PI : Math.PI; }
      const q = Math.cos(turn), r = Math.sin(turn), y = q * d - r * c; return {x, y, turn, skew: y ? (q * c + r * d) / y : 0, e, f};
    }, p = parts(m), q = parts(n), mix = k => p[k] + (q[k] - p[k]) * t;
    if (q.turn - p.turn > Math.PI) q.turn -= 2 * Math.PI; else if (p.turn - q.turn > Math.PI) q.turn += 2 * Math.PI;
    const c = Math.cos(mix('turn')), r = Math.sin(mix('turn')), x = mix('x'), y = mix('y'), k = mix('skew') * y;
    return [c * x, r * x, c * k - r * y, r * k + c * y, mix('e'), mix('f')];
  }
  const single = (p, v) => v instanceof Mix || p === 'transform' || !v || v === 'none' ? v : `${p}(${splitValues(v).slice(0, 2).join(', ')})`; // translate: 1px 2px as a function
  function betweenTransforms(p, a, b, t, s) {
    a = single(p, a); b = single(p, b);
    if (a instanceof Mix || b instanceof Mix) return new Mix(a, b, t);
    const x = functions(a), y = functions(b), n = Math.max(x.length, y.length), out = [];
    const none = {translate: ['0px', '0px'], scale: [1, 1], rotate: [0], rotateX: [0], rotateY: [0], skew: [0, 0], matrix: [1, 0, 0, 1, 0, 0]};
    for (let k = 0; k < n; k++) {
      const f = (x[k] ?? y[k]).f; if ((y[k] ?? x[k]).f !== f) return new Mix(a, b, t);
      const u = x[k]?.a ?? none[f], v = y[k]?.a ?? none[f];
      if (f === 'matrix') { out.push(`matrix(${mixMatrix(u, v, t).map(num).join(', ')})`); continue; }
      out.push(`${f}(${u.map((c, i) => f === 'translate' ? betweenLengths(c, v[i], t, s) : num(c + (v[i] - c) * t) + (f === 'scale' ? '' : 'deg')).join(', ')})`);
    }
    return p === 'transform' ? out.join(' ') || 'none' : out.length ? out[0].slice(p.length + 1, -1).split(', ').join(' ') : 'none';
  }
  function betweenLengths(a, b, t, s) {
    const m = /^(-?[\d.]+)([a-z%]*)$/i.exec(a), n = /^(-?[\d.]+)([a-z%]*)$/i.exec(b);
    if (m && n && (m[2] === n[2] || !+m[1] || !+n[1])) return num(+m[1] + (n[1] - m[1]) * t) + ((+n[1] ? n[2] : m[2]) || 'px');
    const part = v => /%/.test(v) ? v.replace(/^calc/, '') : num(len(v, 0, s['font-size']) ?? 0);
    return `calc((${part(a)}) * ${num(1 - t)} + (${part(b)}) * ${num(t)})`;
  }
  const isMoved = s => TRANSFORMS.some(p => s[p] && s[p] !== 'none');
  const moves = b => !b.anon && b.s && (b.display !== 'inline' || b.replaced) && isMoved(b.s); // an anonymous box has its parent's style
  // The matrix of a laid out box in the space of its parent, or null.
  function transformOf(b) {
    const s = b.s; if (b.x == null || !moves(b)) return null;
    let m = [1, 0, 0, 1, 0, 0]; const fs = s['font-size'];
    for (const p of ['translate', 'rotate', 'scale']) if (s[p] && s[p] !== 'none') m = mul(m, matrixOf(single(p, s[p]), b.w, b.h, fs));
    if (s.transform) m = mul(m, matrixOf(s.transform, b.w, b.h, fs));
    let [x = '50%', y = '50%'] = splitValues(s['transform-origin'] ?? b.origin ?? ''); if (/^(top|bottom)$/.test(x) || /^(left|right)$/.test(y)) [x, y] = [y, x];
    const at = (v, full) => ({left: 0, top: 0, center: full / 2, right: full, bottom: full})[v] ?? len(v, full, fs) ?? full / 2, ox = b.x + at(x, b.w), oy = b.y + at(y, b.h);
    return mul(mul([1, 0, 0, 1, ox, oy], m), [1, 0, 0, 1, -ox, -oy]);
  }
  // How a matrix is drawn: at rest on whole device pixels, with text and corners made at the size they are shown; while
  // it moves they are made at a few sizes only (factors of 1.41) and scaled by the GPU.
  const drawnAs = new WeakMap(); // element -> its matrix in the frame before
  function drawing(el, m) {
    const key = m.join(), rest = (drawnAs.get(el) ?? key) === key, size = Math.max(Math.hypot(m[0], m[1]), Math.hypot(m[2], m[3])), dpr = win.devicePixelRatio || 1; drawnAs.set(el, key); if (!rest) restless = true;
    const k = rest ? Math.max(.05, Math.min(8, size)) : Math.max(.5, Math.min(4, 2 ** (Math.ceil(Math.log2(size || 1) * 2 - 1e-6) / 2)));
    return {k, m: rest && !m[1] && !m[2] ? [...m.slice(0, 4), Math.round(m[4] * dpr) / dpr, Math.round(m[5] * dpr) / dpr] : m};
  }

  // ---------- shadows ----------
  // box-shadow and text-shadow: a list of {x, y, blur, spread, color, inset}, the first drawn on top.
  const parsedShadows = new Map();
  function shadows(v, s) {
    if (!v || v === 'none') return [];
    const key = v + '|' + s.color + '|' + s['font-size'];
    let r = parsedShadows.get(key);
    if (!r) {
      if (parsedShadows.size > 2000) parsedShadows.clear();
      r = [];
      for (const one of splitTop(v)) {
        const lengths = []; let c = s.color, inset = false;
        for (const p of splitValues(one)) { if (/^inset$/i.test(p)) inset = true; else if (/^([-+.\d]|(?:calc|min|max|clamp)\()/.test(p)) lengths.push(len(p.replace(/^\+/, ''), null, s['font-size']) ?? 0); else c = color(p, s.color); }
        if (lengths.length < 2 || !c) { if (c) note('JS_UI_CSS_UNSUPPORTED', 'the shadow ' + one); continue; }
        r.push({x: lengths[0], y: lengths[1], blur: Math.max(0, lengths[2] ?? 0), spread: lengths[3] ?? 0, color: c, inset});
      }
      parsedShadows.set(key, r);
    }
    return r;
  }

  // ---------- filters and masks ----------
  // filter as [name, value]: a number, a length in px, turns or one shadow; an unknown function makes the whole list invalid.
  const parsedFilters = new Map();
  function filters(v, s) {
    if (!v || v === 'none') return [];
    const key = v + '|' + s.color + '|' + s['font-size']; let r = parsedFilters.get(key); if (r) return r;
    if (parsedFilters.size > 2000) parsedFilters.clear();
    r = [];
    for (const one of splitValues(v)) {
      const m = /^([\w-]+)\((.*)\)$/s.exec(one.trim()), name = m?.[1].toLowerCase(), f = FILTERS[name], arg = m?.[2].trim(); let x;
      if (name === 'url') { note('JS_UI_CSS_UNSUPPORTED', 'filter: ' + one + ' (an SVG filter; not applied)'); continue; }
      if (f) {
        if (name === 'drop-shadow') x = shadows(arg, s)[0]; else if (name === 'blur') x = len(arg || f[0], null, s['font-size']); else if (name === 'hue-rotate') x = turns(arg || f[0]);
        else x = arg ? /^[-+]?[\d.]+(e[-+]?\d+)?%?$/i.test(arg) ? parseFloat(arg) / (arg.endsWith('%') ? 100 : 1) : null : f[0];
        if (typeof x === 'number' && name !== 'hue-rotate') x = x < 0 ? null : Math.min(x, f[2] ?? Infinity);
      }
      if (x == null || Number.isNaN(x)) { note('JS_UI_CSS_UNSUPPORTED', 'filter: ' + v); r = []; break; }
      r.push([name, x]);
    }
    parsedFilters.set(key, r); return r;
  }
  function betweenFilters(a, b, t, s) {
    const x = filters(a, s), y = filters(b, s), none = n => filters(`${n}(${FILTERS[n][1]})`, s)[0], out = [];
    for (let k = 0; k < Math.max(x.length, y.length); k++) {
      const [n, u] = x[k] ?? none(y[k][0]), [m, v] = y[k] ?? none(n); if (n !== m) return undefined;
      const mix = (p, q) => num(p + (q - p) * t);
      out.push(n + '(' + (n === 'drop-shadow' ? `${mix(u.x, v.x)}px ${mix(u.y, v.y)}px ${num(Math.max(0, +mix(u.blur, v.blur)))}px ${css(mixColor(u.color, v.color, t))}` : n === 'hue-rotate' ? mix(u, v) + 'turn' : num(Math.max(0, +mix(u, v))) + (n === 'blur' ? 'px' : '')) + ')');
    }
    return out.join(' ') || 'none';
  }
  // The color functions as [3 x 3 for red, green and blue, what is added, what alpha is multiplied by].
  function tint(name, v) {
    const row = (a, b, c) => [a, b, c], k = 1 - v, flat = (m, add = 0, alpha = 1) => [0, ...m, add, alpha].map(R6), all = (x, add) => flat([x, 0, 0, 0, x, 0, 0, 0, x], add);
    switch (name) {
      case 'brightness': return all(v); case 'contrast': return all(v, .5 - .5 * v); case 'invert': return all(1 - 2 * v, v); case 'opacity': return flat([1, 0, 0, 0, 1, 0, 0, 0, 1], 0, v);
      case 'grayscale': return flat([...row(.2126 + .7874 * k, .7152 - .7152 * k, .0722 - .0722 * k), ...row(.2126 - .2126 * k, .7152 + .2848 * k, .0722 - .0722 * k), ...row(.2126 - .2126 * k, .7152 - .7152 * k, .0722 + .9278 * k)]);
      case 'sepia': return flat([...row(.393 + .607 * k, .769 - .769 * k, .189 - .189 * k), ...row(.349 - .349 * k, .686 + .314 * k, .168 - .168 * k), ...row(.272 - .272 * k, .534 - .534 * k, .131 + .869 * k)]);
      case 'saturate': return flat([...row(.213 + .787 * v, .715 - .715 * v, .072 - .072 * v), ...row(.213 - .213 * v, .715 + .285 * v, .072 - .072 * v), ...row(.213 - .213 * v, .715 - .715 * v, .072 + .928 * v)]);
    }
    const c = Math.cos(v * 2 * Math.PI), d = Math.sin(v * 2 * Math.PI);
    return flat([...row(.213 + c * .787 - d * .213, .715 - c * .715 - d * .715, .072 - c * .072 + d * .928), ...row(.213 - c * .213 + d * .143, .715 + c * .285 + d * .14, .072 - c * .072 - d * .283), ...row(.213 - c * .213 - d * .787, .715 - c * .715 + d * .715, .072 + c * .928 + d * .072)]);
  }
  // What is done to the picture of the box and all in it, in its own px: [0, a color matrix], [1, blur across, down], [2, a shadow].
  function effects(b) {
    const out = [];
    for (const [name, v] of filters(b.s.filter, b.s)) {
      if (name === 'blur') { if (v > 0) out.push([1, R6(v), R6(v)]); }
      else if (name === 'drop-shadow') { if (v.color[3] > 0) out.push([2, R6(v.x), R6(v.y), R6(v.blur), R6(v.blur), ...rgba(v.color, 1)]); }
      else if (v !== FILTERS[name][1] && !(name === 'hue-rotate' && v === 0)) out.push(tint(name, v));
    }
    return out;
  }
  const boxed = (b, what) => b.display !== 'inline' || b.replaced || (note('JS_UI_CSS_UNSUPPORTED', what + ' of an inline element (not applied: give it display: inline-block)'), false);
  const filtered = b => !b.anon && b.s && b.s.filter && b.s.filter !== 'none' && boxed(b, 'filter'), masked = b => !b.anon && b.s && b.s['mask-image'] && b.s['mask-image'] !== 'none' && boxed(b, 'mask');
  // clip-path: a round box {clip}, or shapes {items} (px from the corner of its border box) that are drawn as a mask; null: none.
  const clips = clipper({words, splitTop, len, placeOf, note, betweenLengths});
  const clipped = b => !b.anon && b.s && b.s['clip-path'] && b.s['clip-path'] !== 'none' && boxed(b, 'clip-path');
  // b.m, its margins, becomes its matrix when it is painted: they are b.margin from then on.
  function clipOf(b) {
    const s = b.s, c = b.x != null && clips.parse(s['clip-path']); if (!c) return null;
    if (c.url) { const cut = clipShapes(c.url, b.w, b.h, svgEnv); return cut && {items: cut.length > 1 ? [{o: 1, items: cut[0], cut: cut.slice(1)}] : cut[0], lists: cut}; }
    const e = SIDES.map((_, k) => c.box === 'margin-box' ? -(b.margin ?? b.m)[k] : c.box === 'padding-box' ? b.bd[k] : c.box === 'content-box' || c.box === 'fill-box' ? b.bd[k] + b.pd[k] : 0);
    const p = clips.place(c.shape, [e[3], e[0], b.w - e[1] - e[3], b.h - e[0] - e[2]], s['font-size']);
    if (p.geo) { const one = {geo: p.geo, m: [1, 0, 0, 1, ...p.at], fill: [0, 0, 0, 1], fo: 1, ...p.odd && {odd: 1}}; return {items: [one], lists: [[one]]}; }
    const [x, y, w, h] = p.box, r = [b.x + x, b.y + y, w, h]; if (!(w > 0 && h > 0)) return {clip: [r[0], r[1], 0, 0]};
    let round = p.radius;
    if (Array.isArray(round)) round = Array(4).fill(round).flat();
    else { const v = {'font-size': s['font-size']}; if (c.own) RADII.forEach(q => { v[q] = s[q]; }); else expand('border-radius', round, (q, x) => { v[q] = x; }); round = c.own ? within1(corners(v, b.w, b.h), e.map(q => Math.max(0, q))) : corners(v, w, h); }
    return {clip: roundOff(r, round, null)};
  }
  // backdrop-filter: what is under the box, blurred and tinted, in its shape. It does not see out of an element that is drawn as one picture.
  const behind = b => !b.anon && b.s && b.s['backdrop-filter'] && b.s['backdrop-filter'] !== 'none' && boxed(b, 'backdrop-filter');
  function backdropOf(list, b, r, clip, o) {
    let blur = 0, alpha = o; const tints = [];
    for (const [name, v] of filters(b.s['backdrop-filter'], b.s)) {
      if (name === 'blur') blur = Math.hypot(blur, v);
      else if (name === 'drop-shadow') note('JS_UI_CSS_UNSUPPORTED', 'backdrop-filter: drop-shadow() (nothing is drawn for it)');
      else if (v !== FILTERS[name][1] && !(name === 'hue-rotate' && v === 0)) { const t = tint(name, v); alpha *= t[11]; if (name !== 'opacity') tints.push(t); }
    }
    if (!blur && !tints.length && alpha === o || !(alpha > 0)) return;
    const radius = corners(b.s, r[2], r[3]), many = Array.isArray(radius);
    // Each colour matrix is one more pass over the one before, so that colours are cut off at white in between; where it shows through, one for all.
    const steps = alpha === 1 && tints.length > 1 ? tints : [tints.length ? tints.reduce(then) : null];
    steps.forEach((m, k) => list.push(['D', ...r.map(R2), many ? 0 : R2(radius), k ? 0 : R6(blur), m ? m.map(R6) : 0, R2(alpha), many ? roundOff(r, radius, clip, 1) : clip]));
  }
  // The colour matrix a, then b.
  const then = (a, b) => { const out = [0]; for (let i = 0; i < 3; i++) for (let j = 0; j < 3; j++) out.push([0, 1, 2].reduce((v, k) => v + b[1 + 3 * i + k] * a[1 + 3 * k + j], 0)); return [...out, (b[1] + b[2] + b[3]) * a[10] + b[10], 1]; };
  const holds = b => moves(b) || filtered(b) || behind(b); // the absolute and fixed boxes in b are placed in it
  // The radii of the box w by h: one number where its corners are the same and round, else across and down of each from the top left.
  function corners(s, w, h) {
    const v = RADII.map(p => s[p]), fs = s['font-size']; if (!v[0] && !v[1] && !v[2] && !v[3]) return 0;
    if (v[0] && v[0] === v[1] && v[0] === v[2] && v[0] === v[3] && !/[\s%]/.test(v[0])) return Math.max(0, Math.min(len(v[0], w, fs) ?? 0, w / 2, h / 2));
    const c = v.flatMap(x => { const [a = '0', b = a] = words(x ?? '0'), p = len(a, w, fs) ?? 0, q = len(b, h, fs) ?? 0; return p > 0 && q > 0 ? [p, q] : [0, 0]; });
    const f = Math.min(1, w / (c[0] + c[2]), w / (c[4] + c[6]), h / (c[1] + c[7]), h / (c[3] + c[5])); for (let k = 0; k < 8; k++) c[k] = c[k] * f || 0;
    return c.every(x => Math.abs(x - c[0]) < .005) ? c[0] : c;
  }
  const eight = c => Array.isArray(c) ? c : Array(8).fill(c), R2s = c => Array.isArray(c) ? c.map(R2) : R2(c);
  // The corners inside edges of the widths e, and with those edges outside (which = -1).
  const within1 = (c, e) => eight(c).map((v, k) => [e[3], e[0], e[1], e[0], e[1], e[2], e[3], e[2]][k]).map((d, k) => Math.max(0, eight(c)[k] - d));
  // clip, cut to the box r with corners c of their own (more: px around r that its straight sides leave). Each corner is one of a larger round box.
  function roundOff(r, c, clip, more = 0) {
    const [x, y, w, h] = r, out = [x - more, y - more, w + 2 * more, h + 2 * more]; c = eight(c);
    for (let k = 0; k < 4; k++) { const p = c[2 * k], q = c[2 * k + 1]; if (p > 0 && q > 0) out.push(k === 0 || k === 3 ? x : x - p, k < 2 ? y : y - q, w + p, h + q, p, q); }
    return clip ? intersect(clip, out) : out;
  }

  // ---------- images ----------
  // C# keeps the pixels of each <img> the page shows, by a number; it is told when one goes or changes.
  const images = new Map(); let nextImage = 1, turn = 0;
  // Background images: by address, read when a box first shows one. C# lets go of its pixels 120 frames after the last one did.
  const backdrops = new Map();
  function backdrop(v) {
    const url = /^url\(\s*(["']?)([\s\S]*?)\1\s*\)$/i.exec(v)[2]; let el = backdrops.get(url);
    if (!el) { if (backdrops.size > 64) for (const [k, e] of backdrops) if (turn - e._shown > 120) backdrops.delete(k); el = document.createElement('img'); el.src = url; backdrops.set(url, el); }
    el._shown = turn; return el.complete && el.naturalWidth && el.naturalHeight ? el : null;
  }
  function imageOf(el) {
    let i = images.get(el);
    if (i && i.gen === el._gen) return i.id;
    if (i) image(i.id, 0, 0, null);
    i = {id: nextImage++, gen: el._gen};
    image(i.id, el.naturalWidth, el.naturalHeight, el.__pixels(), !!el.film); el.__uploaded();
    images.set(el, i); return i.id;
  }
  function dropImages() { for (const [el, i] of images) if (!el.isConnected && !(turn - el._shown <= 120) || i.gen !== el._gen) { image(i.id, 0, 0, null); images.delete(el); } }
  // A 2D canvas on the page: its pixels as a picture, sent again after it was drawn on.
  const faces = new WeakMap();
  function faceOf(el) {
    let f = faces.get(el); if (!f) faces.set(el, f = {complete: true, get naturalWidth() { return el.width; }, get naturalHeight() { return el.height; }, get _gen() { return el._ctx?.version ?? 0; }, get isConnected() { return el.isConnected; }, __pixels: () => el._ctx?.pixels() ?? new Uint8Array(el.width * el.height * 4), __uploaded() { }}); return f;
  }
  function picture(list, b, clip, o) {
    const el = b.tag === 'video' ? b.el._face() : b.tag === 'canvas' ? faceOf(b.el) : b.el; if (!el) return; if (el !== b.el) el._shown = turn; const nw = el.naturalWidth, nh = el.naturalHeight;
    const x = b.x + b.bd[3] + b.pd[3], y = b.y + b.bd[0] + b.pd[0], w = b.w - hpb(b), h = b.h - vpb(b);
    if (!image || !el.complete || !nw || !nh || w <= 0 || h <= 0 || o <= 0) return;
    let to = [x, y, w, h], from = [0, 0, nw, nh], fit = b.s['object-fit'] || (b.tag === 'video' ? 'contain' : 'fill');
    if (fit === 'scale-down') fit = nw <= w && nh <= h ? 'none' : 'contain';
    if (fit !== 'fill') {
      const k = fit === 'contain' ? Math.min(w / nw, h / nh) : fit === 'cover' ? Math.max(w / nw, h / nh) : 1;
      const dw = Math.min(w, nw * k), dh = Math.min(h, nh * k);
      to = [x + (w - dw) / 2, y + (h - dh) / 2, dw, dh]; from = [(nw - dw / k) / 2, (nh - dh / k) / 2, dw / k, dh / k];
    }
    const vec = el._vector && sized(el, to[2] * nw / from[2], to[3] * nh / from[3]); if (vec) from = from.map((v, k) => v * (k % 2 ? vec[2] / nh : vec[1] / nw));
    let radius = corners(b.s, b.w, b.h); const around = SIDES.map((_, k) => b.bd[k] + b.pd[k]);
    if (Array.isArray(radius) || radius > 0 && (el.film || around.some(v => v !== around[0]))) { clip = roundOff([x, y, w, h], within1(radius, around), clip, 1); radius = 0; } else radius = Math.max(0, radius - around[0]);
    list.push(['i', ...to.map(R2), vec ? vec[0] : imageOf(el), from.map(R2), to[2] === w && to[3] === h ? R2(radius) : 0, R2(o), clip]);
  }
  // <svg>: the picture of its shapes at the size it is shown, made again when a shape, a style or the size changes.
  const drawings = new Map(); let sharp = 0; // svg -> {key, id, at}; the finest devicePixelRatio of the window (the page's may be lower to save time)
  const svgEnv = {color: (v, c) => color(v, c), len: (v, base, fs) => len(v, base, fs), byId: id => document.getElementById(id), note,
    local: (s, [x, y, w, h]) => transformOf({s, x, y, w, h, display: 'block', origin: '0px 0px'}), get styles() { return styles; }, restyle: (el, parent) => restyle(el, parent), clip: clips, cased: (t, s) => transform(t, s), glyphs: (t, s) => glyphs(t, s)};
  // The outlines of a text in <svg>, placed as the text of the page is (with its kerning).
  const outlined = new Map();
  function glyphs(t, s) {
    const n = ownFont(s, t), px = s['font-size'], w = s['font-weight'], key = [n, px, w, n ? s['font-family'] + '|' + s['font-style'] + '|' + pageFonts.version : '', t].join('|'); let r = outlined.get(key); if (r) return r;
    r = outlines(t, n ? familiesOf(s['font-family']) : ['system-ui'], w, n ? Math.max(0, ['normal', 'oblique', 'italic'].indexOf(s['font-style'])) : 0, px);
    const l = t && advances?.(t, 200, w, n);
    if (l) { const at = l.split(',').map(v => v * px / 200); let k = 0, was = 0; for (const [i, c] of [...t].entries()) { k += c.length; r.chars[i][0] = at[k - 1] - was; was = at[k - 1]; } }
    if (outlined.size > 1000) outlined.clear(); outlined.set(key, r); return r;
  }
  const contentOfBox = b => [b.x + b.bd[3] + b.pd[3], b.y + b.bd[0] + b.pd[0], b.w - hpb(b), b.h - vpb(b)];
  function vector(list, b, clip, o, k) {
    const [x, y, w, h] = contentOfBox(b); if (!(w > 0 && h > 0)) return;
    b.shapes = shapesOf(b.el, b.s, w, h, svgEnv); if (!image || o <= 0) return;
    sharp = Math.max(sharp, win.devicePixelRatio || 1); const q = sharp * k, left = Math.round(x * q), top = Math.round(y * q), width = Math.round((x + w) * q) - left, height = Math.round((y + h) * q) - top;
    const free = b.s['overflow-x'] === 'visible' && b.s['overflow-y'] === 'visible', key = JSON.stringify([w, h, width, height, free, b.shapes.items]); let d = drawings.get(b.el);
    if (d?.key !== key) {
      const p = width > 0 && height > 0 ? drawSvg(b.shapes.items, [width / w, 0, 0, height / h, 0, 0], q, free ? null : [width, height]) : null;
      if (d?.id) image(d.id, 0, 0, null);
      d = {key, id: p ? nextImage++ : 0, at: p && [p.x, p.y, p.width, p.height]}; if (p) image(d.id, p.width, p.height, p.pixels); drawings.set(b.el, d);
    }
    d.turn = turn; if (!d.id) return;
    const [u, v, dw, dh] = d.at; list.push(['i', ...[(left + u) / q, (top + v) / q, dw / q, dh / q].map(R6), d.id, [0, 0, dw, dh], 0, R2(o), clip]);
  }
  // SVG files (<img>, backgrounds, masks, textures): laid out once, drawn at each size they are shown at.
  document._drawSvg = root => {
    const ids = new Map(), sheets = [], walk = e => { const id = e.getAttribute('id'); if (id && !ids.has(id)) ids.set(id, e); if (e.localName === 'style') sheets.push(e.textContent); for (const c of e.children) walk(c); }; walk(root);
    const apart = {root}, all = computeStyles([...uaRules, ...sheets.flatMap(t => parseSheet(t, 1))], null, apart), env = {...svgEnv, styles: all, restyle: apart.restyle, byId: id => ids.get(id) ?? null};
    const n = naturalSvg(root), [width, height] = concrete(n, 300, 150); let made = null;
    return {n, width: Math.round(width), height: Math.round(height), pixels(W, H) {
      const own = viewBox(root), w = own ? W : width, h = own ? H : height, key = w + 'x' + h; if (made?.key !== key) made = {key, items: shapesOf(root, all.get(root), w, h, env).items};
      const p = drawSvg(made.items, [W / w, 0, 0, H / h, 0, 0], 1, [W, H]), out = new Uint8Array(W * H * 4);
      if (p) for (let y = 0; y < p.height; y++) out.set(p.pixels.subarray(y * p.width * 4, (y + 1) * p.width * 4), ((p.y + y) * W + p.x) * 4);
      return out;
    }};
  };
  // The size of a picture that has not all of its own: within the room there is.
  const concrete = (n, w, h) => n.w != null ? [n.w, n.h ?? h] : n.h != null ? [w, n.h] : n.shape ? w / h > n.shape ? [h * n.shape, h] : [w, w / n.shape] : [w, h];
  // The picture of an SVG file for the size w x h (CSS px): [its number, its width and height in pixels].
  const arts = new Map(); let grain = 1; // el -> {gen, sizes: "WxH" -> {id, turn}}; how much larger than CSS px what is drawn now is
  function sized(el, w, h) {
    sharp = Math.max(sharp, win.devicePixelRatio || 1); const q = Math.min(sharp * grain, 4096 / Math.max(w, h)), W = Math.max(1, Math.round(w * q)), H = Math.max(1, Math.round(h * q)), key = W + 'x' + H;
    let a = arts.get(el); if (a && a.gen !== el._gen) { dropArt(a); a = null; } if (!a) arts.set(el, a = {gen: el._gen, sizes: new Map()});
    let d = a.sizes.get(key); if (!d) { a.sizes.set(key, d = {id: nextImage++}); image(d.id, W, H, el._vector.pixels(W, H)); } d.turn = turn; return [d.id, W, H];
  }
  const dropArt = a => { for (const d of a.sizes.values()) image(d.id, 0, 0, null); };
  function dropArts() { for (const [el, a] of arts) { for (const [k, d] of a.sizes) if (turn - d.turn > (a.sizes.size > 4 ? 2 : 120)) { image(d.id, 0, 0, null); a.sizes.delete(k); } if (!a.sizes.size) arts.delete(el); } }
  const cutouts = new Map(); // element -> the picture of its clip-path, kept in the same way
  function cutout(list, b, shapes, k) {
    if (!image) return; sharp = Math.max(sharp, win.devicePixelRatio || 1); const q = sharp * k, key = JSON.stringify([q, shapes]); let d = cutouts.get(b.el);
    if (d?.key !== key) {
      const p = drawSvg(shapes, [q, 0, 0, q, 0, 0], q, null); if (d?.id) image(d.id, 0, 0, null);
      d = {key, id: p ? nextImage++ : 0, at: p && [p.x, p.y, p.width, p.height]}; if (p) image(d.id, p.width, p.height, p.pixels); cutouts.set(b.el, d);
    }
    d.turn = turn; if (!d.id) return; const [u, v, w, h] = d.at; list.push(['i', ...[(Math.round(b.x * q) + u) / q, (Math.round(b.y * q) + v) / q, w / q, h / q].map(R6), d.id, [0, 0, w, h], 0, 1, null]);
  }
  function dropDrawings() { for (const all of [drawings, cutouts]) for (const [el, d] of all) if (!el.isConnected || turn - d.turn > 120) { if (d.id) image(d.id, 0, 0, null); all.delete(el); } }
  function substitute(value, vars) {
    let guard = 0;
    while (value.includes('var(') && guard++ < 16) {
      const m = /var\(\s*(--[\w-]+)\s*(?:,\s*([^()]*(?:\([^()]*\))?[^()]*))?\)/.exec(value); if (!m) return null;
      const v = vars[m[1]] ?? m[2]; if (v == null) return null;
      value = value.replace(m[0], v.trim());
    }
    return value;
  }
  const spacing = (v, fs) => typeof v === 'number' ? v : (v && v !== 'normal' ? len(v, fs, fs) : 0) || 'normal';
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
      if (MATHS.test(v)) return math(v, base, fs);
      if (v === 'thin') return 1; if (v === 'medium') return 3; if (v === 'thick') return 5;
      note('JS_UI_CSS_UNSUPPORTED', 'the length ' + v); return null;
    }
    const n = +m[1];
    switch (m[2]) {
      case '%': return base == null ? null : n * base / 100;
      case 'em': return n * fs; case 'rem': return n * rootSize; case 'pt': return n * 4 / 3; case 'ch': case 'ex': return n * fs / 2;
      case 'vw': return n * win.innerWidth / 100; case 'vh': return n * win.innerHeight / 100;
      case 'vmin': return n * Math.min(win.innerWidth, win.innerHeight) / 100; case 'vmax': return n * Math.max(win.innerWidth, win.innerHeight) / 100;
      default: return n;
    }
  }
  // calc(), min(), max(), clamp() and the other functions over lengths, in CSS pixels; null: not known (a % of nothing) or not one.
  // rem: what a rem is, where it is not the root's font size (media queries).
  const FUNCTIONS = {calc: a => a, min: Math.min, max: Math.max, clamp: (a, b, c) => Math.max(a, Math.min(b, c)), abs: Math.abs, sign: Math.sign, sqrt: Math.sqrt, pow: Math.pow, hypot: Math.hypot, exp: Math.exp, log: (a, b) => b === undefined ? Math.log(a) : Math.log(a) / Math.log(b),
    sin: Math.sin, cos: Math.cos, tan: Math.tan, mod: (a, b) => a - b * Math.floor(a / b), rem: (a, b) => a % b, round: (a, b = 1) => Math.round(a / b) * b};
  function math(v, base, fs, rem) {
    const parts = String(v).toLowerCase().match(/[-+]?(?:\d+\.?\d*|\.\d+)(?:e[-+]?\d+)?(?:%|[a-z]+)?|[a-z][a-z-]*\(?|[-+*/(),]/g) ?? []; let k = 0, bad = false;
    const wrong = () => { bad = true; return NaN; }, spaced = String(v).toLowerCase();
    const atom = () => {
      const p = parts[k++]; if (p === undefined) return wrong();
      if (p === '(') { const r = sum(); if (parts[k++] !== ')') return wrong(); return r; }
      if (p.endsWith('(')) { const f = FUNCTIONS[p.slice(0, -1)], a = []; if (!f) return wrong(); if (p === 'round(' && /^(nearest|up|down|to-zero)$/.test(parts[k] ?? '')) k += 2; do a.push(sum()); while (parts[k] === ',' && ++k); if (parts[k++] !== ')') return wrong(); return f(...a); }
      if (p === '-') return -atom(); if (p === '+') return atom(); const m = /^([-+]?[\d.]+(?:e[-+]?\d+)?)(.*)$/.exec(p); if (!m) return p === 'pi' ? Math.PI : p === 'e' ? Math.E : p === 'infinity' ? Infinity : wrong();
      const n = +m[1]; switch (m[2]) { case '': return n; case 'deg': return n * Math.PI / 180; case 'turn': return n * 2 * Math.PI; case 'rad': return n; case 'rem': if (rem) return n * rem; }
      const r = len(m[1] + m[2], base, fs); if (r == null) return m[2] === '%' ? NaN : wrong(); return r;
    };
    const product = () => { let r = atom(); while (parts[k] === '*' || parts[k] === '/') r = parts[k++] === '*' ? r * atom() : r / atom(); return r; };
    // "a -b" comes as two parts without a sign of their own between them: a sum (calc() asks for spaces around it, so it is rare).
    const sum = () => { let r = product(); for (;;) { const p = parts[k]; if (p === '+' || p === '-') { k++; const b = product(); r = p === '+' ? r + b : r - b; } else if (p !== undefined && /^[-+][\d.]/.test(p)) r += product(); else return r; } };
    const r = sum(); if (bad || k < parts.length) { note('JS_UI_CSS_UNSUPPORTED', 'the length ' + spaced); return null; } return Number.isNaN(r) ? null : Math.max(-1e7, Math.min(1e7, r));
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
  // background-position as [x, y], background-size as [width, height] or one word.
  function placeOf(v) {
    const near = {left: '0%', top: '0%', center: '50%', right: '100%', bottom: '100%'}, w = words(v);
    if (w.length > 2) {
      const out = ['50%', '50%'];
      for (let k = 0; k < w.length; k++) { const p = w[k]; if (p === 'center') continue; const from = near[p]; let by = null; if (w[k + 1] && !near[w[k + 1]]) by = w[++k].replace(/^calc/, ''); out[p === 'top' || p === 'bottom' ? 1 : 0] = !by ? from : from === '0%' ? 'calc(' + by + ')' : 'calc(100% - ' + by + ')'; }
      return out;
    }
    let [x, y = 'center'] = w; if (/^(top|bottom)$/.test(x) || /^(left|right)$/.test(y)) [x, y] = [y, x];
    return [near[x] ?? x, near[y] ?? y];
  }
  const sizeOf = v => { const [w, h = 'auto'] = words(v); return w === 'cover' || w === 'contain' ? [w] : [w, h]; };
  // A gradient as stops [t, r, g, b, a] and dir: 'h' or 'v' (along the box), or its shape [kind, a, b, c, d, repeat] in px of its tile:
  // 0 a line (t = (x - a) * c + (y - b) * d), 1 an ellipse (centre a, b and radii c, d), 2 around a point (centre a, b, from the turn c).
  // w, h: the size of its tile.
  const turns = v => { const m = /^([-+\d.]+)(deg|grad|rad|turn)?$/.exec(v); return m && (m[2] || +m[1] === 0) ? +m[1] / {deg: 360, grad: 400, rad: 2 * Math.PI, turn: 1}[m[2] ?? 'deg'] : null; };
  function gradient(v, current, w, h, fs) {
    const m = /^(repeating-)?(linear|radial|conic)-gradient\((.*)\)$/is.exec(v.trim()), no = why => { note('JS_UI_CSS_UNSUPPORTED', 'background-image: ' + v.slice(0, 40) + why + ' (not drawn)'); return null; };
    if (!m) return no('');
    const kind = m[2].toLowerCase(), args = splitTop(m[3]), repeat = m[1] ? 1 : 0;
    let first = args[0].trim().toLowerCase(), dir, size, turned = false;
    if (/(^|\s)in\s/.test(first)) return no(' (colors in another space)');
    if (kind === 'linear') {
      let t = turns(first), to = /^to\s+(.*)$/.exec(first)?.[1].split(/\s+/); if (t != null || to) args.shift(); else t = .5;
      if (to) { const x = to.includes('right') ? 1 : to.includes('left') ? -1 : 0, y = to.includes('bottom') ? 1 : to.includes('top') ? -1 : 0; t = Math.atan2(x && y ? x * h : x, x && y ? -y * w : -y) / (2 * Math.PI); }
      t -= Math.floor(t); const quarter = Math.round(t * 4) % 4;
      if (Math.abs(t * 4 - Math.round(t * 4)) < 1e-6 && !repeat) { dir = quarter % 2 ? 'h' : 'v'; turned = quarter === 0 || quarter === 3; size = quarter % 2 ? w : h; }
      else { const x = Math.sin(t * 2 * Math.PI), y = -Math.cos(t * 2 * Math.PI); size = Math.abs(w * x) + Math.abs(h * y); dir = [0, w / 2 - x * size / 2, h / 2 - y * size / 2, x / size, y / size, repeat]; }
    } else {
      const at = /(?:^|\s)at\s+(.*)$/.exec(first)?.[1], p = placeOf(at ?? 'center'), x = len(p[0], w, fs) ?? w / 2, y = len(p[1], h, fs) ?? h / 2, own = first.replace(/(?:^|\s)at\s+.*$/, '').trim();
      if (kind === 'conic') { const from = /^from\s+(\S+)$/.exec(own); if (from || at) args.shift(); size = 0; dir = [2, x, y, from ? turns(from[1]) ?? 0 : 0, 0, repeat]; }
      else {
        const shaped = /^(circle|ellipse|closest-|farthest-|[-+.\d]|(?:calc|min|max|clamp)\()/.test(own); if (shaped || at) args.shift();
        const l = shaped ? words(own) : [], how = l.find(q => /^(closest|farthest)-/.test(q)) ?? 'farthest-corner', sizes = l.filter(q => /^([-+.\d]|(?:calc|min|max|clamp)\()/.test(q)), circle = l.includes('circle') || sizes.length === 1;
        const pick = how.startsWith('closest') ? Math.min : Math.max, sx = pick(Math.abs(x), Math.abs(w - x)), sy = pick(Math.abs(y), Math.abs(h - y)); let rx, ry;
        if (sizes.length) { rx = len(sizes[0], w, fs) ?? 0; ry = sizes.length > 1 ? len(sizes[1], h, fs) ?? 0 : rx; }
        else if (circle) rx = ry = how.endsWith('side') ? pick(sx, sy) : Math.hypot(sx, sy); else { const k = how.endsWith('side') ? 1 : Math.SQRT2; rx = sx * k; ry = sy * k; }
        rx = Math.max(rx, 1e-3); ry = Math.max(ry, 1e-3); size = rx; dir = [1, x, y, rx, ry, repeat];
      }
    }
    const place = q => q.endsWith('%') ? parseFloat(q) / 100 : kind === 'conic' ? turns(q) ?? 0 : size > 0 ? (len(q, size, fs) ?? 0) / size : 0;
    const stops = args.flatMap(q => { const p = splitValues(q), c = color(p[0], current), at = p.slice(1).map(place); return at.length ? at.map(x => ({c, at: x})) : [{c, at: null}]; });
    if (stops.some(s => !s.c) || stops.length < 2) return null;
    stops.forEach((s, i) => { if (s.at == null) s.at = i === 0 ? 0 : i === stops.length - 1 ? 1 : null; });
    // A place before an earlier one moves up to it; those without one are spread between their neighbours.
    let top = -Infinity; for (const s of stops) if (s.at != null) top = s.at = Math.max(s.at, top);
    for (let i = 1; i < stops.length - 1; i++) if (stops[i].at == null) { let j = i; while (stops[j].at == null) j++; const a = stops[i - 1].at, b = stops[j].at; for (let k = i; k < j; k++) stops[k].at = a + (b - a) * (k - i + 1) / (j - i + 1); }
    let out = stops.map(s => [s.at, ...s.c]);
    if (turned) out = out.reverse().map(s => [1 - s[0], ...s.slice(1)]);
    return {dir, stops: out};
  }

  // ---------- text ----------
  const measured = new Map(), tongueOf = l => /^zh(-hant|-tw|-hk|-mo)|^yue/.test(l) ? 2 : /^zh/.test(l) ? 1 : /^ko(-|$)/.test(l) ? 3 : 0;
  // The number of the page's own fonts (fonts.js) for a text, 0: the engine's UI font, -1 to -3: its font for Chinese (simplified, traditional) and Korean.
  const ownFont = (s, t) => s['font-family'] && pageFonts.used ? pageFonts.stack(s['font-family'], s['font-weight'], s['font-style'] ?? 'normal', installed)?.list(t) || -(s.tongue ?? 0) : -(s.tongue ?? 0);
  // The weight in a display list entry: with fonts of the page's own [weight, their number].
  const face = (s, t) => { const n = ownFont(s, t); return n ? [s['font-weight'], n] : s['font-weight']; };
  // [width, height], and in the page's own fonts the ascent, the line gap and the height of an x.
  function textSize(t, s) {
    const px = s['font-size'], w = s['font-weight'], n = ownFont(s, t), key = w + (n ? '/' + n : '') + '|' + px + '|' + t;
    let r = measured.get(key);
    if (!r) {
      if (measured.size > 20000) measured.clear();
      const dpr = win.devicePixelRatio || 1;
      r = measure(t, Math.min(256, Math.max(1, px * dpr)), w, n).split(',').map(v => v / dpr); measured.set(key, r);
    }
    return r;
  }
  // letter-spacing adds to the width of each character (a combining mark is part of the one before).
  const count = t => { let n = 0; for (const c of t) if (!/[\p{M}\u200d]/u.test(c)) n++; return n; };
  const wordWidth = (t, s) => textSize(t, s)[0] + (typeof s['letter-spacing'] === 'number' ? s['letter-spacing'] * count(t) : 0);
  // Between two characters in a font of the page's own: with their kerning over the space.
  const spaceWidth = (s, a, b) => ownFont(s, ' ') ? a && b ? Math.max(0, textSize(a + ' ' + b, s)[0] - textSize(a, s)[0] - textSize(b, s)[0]) : textSize(' ', s)[0] : Math.max(0, textSize('x x', s)[0] - textSize('xx', s)[0]);
  const lineHeightOf = s => {
    const v = s['line-height'];
    if (v == null || v === 'normal') { const r = textSize('Xg', s); return r[1] + (r[3] ?? 0); }
    if (/^[\d.]+$/.test(v)) return +v * s['font-size'];
    return len(v, s['font-size'], s['font-size']) ?? textSize('Xg', s)[1];
  };
  // How a style's text stands on its baseline, in whole device pixels as in Chrome: a and h: its ascent and height, up and down: its line's height over and under the baseline.
  let stood = new Map(); // in this layout
  function standing(s) {
    const known = stood.get(s); if (known) return known;
    const dpr = win.devicePixelRatio || 1, r = textSize('Xg', s), high = lineHeightOf(s), a = r[2] ?? Math.round(s['font-size'] * 1.079 * dpr) / dpr, up = a + Math.floor((high - r[1]) / 2 * dpr + 1e-6) / dpr;
    const v = {a, h: r[1], up, down: high - up, s}; stood.set(s, v); return v;
  }
  const transform = (t, s) => s['text-transform'] === 'uppercase' ? t.toUpperCase() : s['text-transform'] === 'lowercase' ? t.toLowerCase() : t;

  // ---------- boxes ----------
  const TABLED = new Set(['table', 'td', 'th', 'col', 'colgroup', 'tr', 'thead', 'tbody', 'tfoot']);
  const inner = d => d === 'table' || d === 'inline-table' ? 'table' : d === 'flex' || d === 'inline-flex' ? 'flex' : d === 'grid' || d === 'inline-grid' ? 'grid' : 'block'; // how a box lays out what is in it
  const REPLACED = new Set(['input', 'select', 'canvas', 'img', 'video', 'textarea', 'iframe', 'progress', 'meter', '::marker']);
  const drawnCanvas = el => el.localName === 'canvas' && !gameOf(el), gameOf = el => el.localName === 'canvas' && el._kind !== '2d' && (el._kind != null || !document.body.getElementsByTagName('canvas').some(c => c._kind === 'webgl2')); // a 2D canvas, or one still without a context beside the game's, is a picture on the page
  // The marker of a list item: a shape with its size, or a text.
  const letters = (n, from, count) => { let t = ''; for (; n > 0; n = Math.floor((n - 1) / count)) t = String.fromCodePoint(from + (n - 1) % count) + t; return t; };
  const roman = n => { let t = ''; for (const [v, c] of [[1000, 'm'], [900, 'cm'], [500, 'd'], [400, 'cd'], [100, 'c'], [90, 'xc'], [50, 'l'], [40, 'xl'], [10, 'x'], [9, 'ix'], [5, 'v'], [4, 'iv'], [1, 'i']]) while (n >= v) { t += c; n -= v; } return t; };
  function markOf(el, s) {
    const type = s['list-style-type']; if (!type || type === 'none' || s.mark?.display === 'none' || s.mark?.content === 'none') return null;
    if (s.mark?.content && s.mark.content !== 'normal') return {text: contentOf(s.mark.content, el) ?? ''}; if (/^["']/.test(type)) return {text: type.slice(1, -1)};
    if (/^(disc|circle|square|disclosure-open|disclosure-closed)$/.test(type)) return {shape: type};
    const list = el.parentElement, back = list?.localName === 'ol' && list.hasAttribute('reversed'), items = list ? list.children.filter(c => c.localName === 'li') : [el], start = parseInt(list?.localName === 'ol' ? list.getAttribute('start') : ''); let n = Number.isFinite(start) ? start : back ? items.length : 1;
    for (const c of items) { const own = parseInt(c.getAttribute('value')); if (Number.isFinite(own)) n = own; if (c === el) break; n += back ? -1 : 1; }
    const t = {decimal: n, 'decimal-leading-zero': String(n).padStart(2, '0'), 'lower-alpha': letters(n, 97, 26), 'lower-latin': letters(n, 97, 26), 'upper-alpha': letters(n, 65, 26), 'upper-latin': letters(n, 65, 26), 'lower-greek': letters(n, 0x3b1, 24), 'lower-roman': roman(n), 'upper-roman': roman(n).toUpperCase()}[type];
    if (t === undefined) note('JS_UI_CSS_UNSUPPORTED', 'list-style-type: ' + type + ' (drawn as decimal)'); return {text: (t || n) + '. '};
  }
  const ratioOf = b => { const v = b.anon ? null : b.s['aspect-ratio']; if (!v || v === 'auto') return null; const m = /([\d.]+)(?:\s*\/\s*([\d.]+))?/.exec(v); return m && +m[1] > 0 && !(m[2] && !+m[2]) ? {r: m[1] / (m[2] ?? 1), auto: /auto/.test(v)} : null; };
  const ratioH = (b, w) => { const r = ratioOf(b); if (!r) return null; return b.s['box-sizing'] === 'border-box' ? w / r.r : Math.max(0, w - hpb(b)) / r.r + vpb(b); };
  const KEYWORD = /^(fit-content|min-content|max-content|stretch|-webkit-fill-available|-webkit-fit-content|-moz-fit-content)$/;
  function build(el, styles, parent) {
    const s = styles.get(el);
    if (!s || s.display === 'none') return null;
    const tag = el.localName;
    if (tag === 'video' || drawnCanvas(el)) restless = true; // its picture changes without a word
    if (tag === 'iframe') note('JS_UI_ELEMENT_UNSUPPORTED', '<iframe> (not drawn)');
    if (tag === 'input' && !isField(el) && !['range', 'checkbox', 'button', 'submit', 'reset', 'radio', 'hidden'].includes(el.type)) note('JS_UI_ELEMENT_UNSUPPORTED', '<input type=' + el.type + '> (drawn as a box with its value; not editable)');
    if ((tag === 'video' || tag === 'audio') && el.hasAttribute('controls')) note('JS_UI_ELEMENT_UNSUPPORTED', '<' + tag + ' controls> (the controls are not drawn; make them with HTML)');
    const pos = s.position || 'static';
    let display = s.display;
    const item = display === 'list-item', flows = parent && /^(flex|grid)$/.test(inner(parent.display)), float = !flows && pos !== 'absolute' && pos !== 'fixed' && /^(left|right|inline-start|inline-end)$/.test(s.float ?? '') ? (/inline/.test(s.float) && parent?.s.direction === 'rtl' ? /end/ : /left|start/).test(s.float) ? 'left' : 'right' : null;
    if (item) display = 'block'; if (float) display = inner(display);
    if (pos === 'absolute' || pos === 'fixed') display = inner(display);
    else if (parent && /^(flex|grid)$/.test(inner(parent.display))) display = inner(display);
    const box = {el, s, display, pos: pos === 'sticky' ? 'relative' : pos, children: [], tag, svg: tag === 'svg' && !!el._svg, replaced: REPLACED.has(tag) || tag === 'svg' && !!el._svg, pic: tag === 'img' || tag === 'video' || tag === 'svg' && !!el._svg || drawnCanvas(el), field: isField(el), float, clear: s.clear && s.clear !== 'none' ? s.clear : null, sticky: pos === 'sticky', top: tag === 'dialog' && document._top.includes(el)};
    if (box.replaced) return box;
    box.part = partOf(display); const ws = s['white-space'];
    const generated = kind => { const p = shownPseudo && !el.pseudo && pseudos.get(el)?.[kind], c = p && build(p, styles, box); if (c) box.children.push(...c.display === 'contents' ? c.children : [c]); };
    if (item) {
      const m = markOf(el, s); if (m && s['list-style-position'] !== 'inside') box.mark = m;
      else if (m?.shape) box.children.push({el: pseudoOf(el, 'marker'), s: {...bare(box), display: 'inline-block', 'margin-left': m.shape.startsWith('disc') && m.shape !== 'disc' ? '0' : '-1px', 'margin-right': m.shape.startsWith('disclosure') ? '.4em' : '.5em', color: s.mark?.color ?? s.color}, display: 'inline-block', pos: 'static', children: [], tag: '::marker', shape: m.shape, replaced: true});
      else if (m) box.children.push({text: m.text.replace(/ $/, '\u00a0'), s: s.mark ?? s, parent: box});
    }
    generated('before'); const shut = tag === 'details' && !el.hasAttribute('open'), head = tag === 'details' ? el._summary : null;
    if (head) { const c = build(head, styles, box); if (c) box.children.push(c); } else if (tag === 'details') note('JS_UI_ELEMENT_UNSUPPORTED', '<details> without a <summary>');
    const ruby = tag === 'ruby' && el.children.some(c => c.localName === 'rt'); let under = [];
    for (const n of shut ? [] : el.childNodes) {
      if (n === head) continue;
      if (ruby) { if (n.localName === 'rt') { const c = build(n, styles, box); if (c) box.children.push(annotated(box, under, c)); under = []; } else if (n.nodeType === 3 ? n.data.trim() : n.nodeType === 1 && n.localName !== 'rp') { const c = n.nodeType === 3 ? {text: n.data, s, parent: box} : build(n, styles, box); if (c) under.push(c); } continue; }
      if (n.nodeType === 3) { if (n.data) box.children.push({text: n.data, s, parent: box}); continue; }
      if (n.nodeType !== 1) continue;
      if (n.localName === 'br') { box.children.push({br: true, s, parent: box}); continue; }
      const c = build(n, styles, box); if (!c) continue;
      if (c.display === 'contents') { box.children.push(...c.children); continue; }
      box.children.push(c);
    }
    if (under.length) box.children.push(...under); generated('after');
    box.ws = ws; tables.complete(box);
    return box;
  }
  // A piece of <ruby>: the text with its reading over it, both in the middle, one box of the line.
  function annotated(box, under, rt) {
    const base = {anon: true, el: box.el, s: {...bare(box), display: 'block', 'text-align': 'center'}, display: 'block', pos: 'static', children: under, tag: '#anon'}, up = rt.s['font-size'], px = box.s['font-size'];
    rt.s = {...rt.s, height: up + 'px', 'margin-bottom': -.199 * px + 'px', 'line-height': up + 'px'};
    return {anon: true, el: box.el, s: {...bare(box), display: 'inline-block', 'white-space': 'nowrap'}, display: 'inline-block', pos: 'static', children: [rt, base], tag: '#anon', ruby: true};
  }
  const inFlow = b => !b.text && !b.br && (b.pos === 'absolute' || b.pos === 'fixed') ? false : true;
  const isInline = b => b.float ? false : b.text != null || b.br || b.display === 'inline' || b.display === 'inline-block' || b.display === 'inline-flex' || b.display === 'inline-grid' || b.display === 'inline-table' || (b.replaced && b.display !== 'block');
  const sides = (s, name, suffix, base) => SIDES.map(side => len(s[name + '-' + side + suffix], base, s['font-size']) ?? 0);
  function edges(b, cbW) {
    const s = b.s;
    b.m = sides(s, 'margin', '', cbW);
    b.mAuto = SIDES.map(side => s['margin-' + side] === 'auto');
    b.pd = sides(s, 'padding', '', cbW);
    b.bd = SIDES.map(side => { const st = s['border-' + side + '-style']; return !st || st === 'none' || st === 'hidden' ? 0 : len(s['border-' + side + '-width'] ?? 'medium', null, s['font-size']) ?? 0; });
    if (b.part && b.part !== 'table' && b.part !== 'caption') { b.m = [0, 0, 0, 0]; b.mAuto = [false, false, false, false]; if (b.part !== 'cell') b.pd = b.bd = [0, 0, 0, 0]; }
    if (b.half) { b.bd = b.half; if (b.part === 'table') b.pd = [0, 0, 0, 0]; }
    scrolls.room(b); // its bars take room at the right and at the bottom
  }
  const hpb = b => b.pd[1] + b.pd[3] + b.bd[1] + b.bd[3];
  const vpb = b => b.pd[0] + b.pd[2] + b.bd[0] + b.bd[2];
  // What a height in % refers to: the content height of the box around, when it does not depend on what is in it (else null).
  let within = null;
  function inHeight(b, height, f) {
    const was = within, outer = b.outer; b.outer = was; if (!b.anon) within = height == null ? null : Math.max(0, height - vpb(b));
    const r = f(); within = was; b.outer = outer; return r;
  }
  // A width/height declaration as a border-box size, or null.
  function declared(b, prop, base) {
    if (b.part === 'cell' && prop === 'width') return null; // its table gives it one
    if (base == null && prop.endsWith('height')) base = b.outer !== undefined ? b.outer : within;
    const said = b.s[prop], word = typeof said === 'string' && KEYWORD.test(said);
    if (word) {
      if (prop.endsWith('height') || b.sizing) return null; b.sizing = true; // its own width is not asked for while it is worked out
      try { if (b.replaced) return null; if (/stretch|available/.test(said)) return base == null ? null : widest(b, base); const most = () => maxContent(b), least = () => minWidth(b); return said === 'max-content' ? most() : said === 'min-content' ? least() : base == null ? most() : Math.min(most(), Math.max(least(), widest(b, base))); } finally { b.sizing = false; }
    }
    if (prop === 'width' && (said == null || said === 'auto') && !b.replaced && b.s['aspect-ratio']) { const r = ratioOf(b), h = r && declared(b, 'height', null); if (h != null) return b.s['box-sizing'] === 'border-box' ? h * r.r : Math.max(0, h - vpb(b)) * r.r + hpb(b); }
    const v = len(said, base, b.s['font-size']); if (v == null) return null;
    return b.s['box-sizing'] === 'border-box' ? v : v + (prop.includes('width') ? hpb(b) - (b.sb?.[0] ?? 0) : vpb(b) - (b.sb?.[1] ?? 0));
  }
  function clampW(b, w, base) {
    const mx = declared(b, 'max-width', base), mn = declared(b, 'min-width', base);
    if (mx != null) w = Math.min(w, mx); if (mn != null) w = Math.max(w, mn); return w;
  }
  function clampH(b, h, base) {
    const mx = declared(b, 'max-height', base), mn = declared(b, 'min-height', base);
    if (mx != null) h = Math.min(h, mx); if (mn != null) h = Math.max(h, mn); return h;
  }
  // An <svg>'s own width, height (null: none) and shape: its attributes, else its viewBox (as wide as there is room: fluid), else 300 x 150.
  function naturalSvg(el) {
    const own = n => { const m = /^\s*([\d.]+)(px|em|rem|pt|pc|mm|cm|in)?\s*$/i.exec(el.getAttribute(n) ?? ''); return m ? m[1] * ({em: 16, rem: 16, pt: 4 / 3, pc: 16, mm: 96 / 25.4, cm: 96 / 2.54, in: 96}[m[2]?.toLowerCase()] ?? 1) : null; }, v = viewBox(el); let w = own('width'), h = own('height');
    const shape = w && h ? w / h : v ? v[2] / v[3] : null; if (shape) { w ??= h == null ? null : h * shape; h ??= w == null ? null : w / shape; } return {w, h, shape};
  }
  const vectorOf = b => b.svg ? naturalSvg(b.el) : b.tag === 'img' ? b.el._vector?.n : null; // of an <svg>, or an <img> of an SVG file
  const fluid = b => { const n = vectorOf(b); if (!n || declared(b, 'height', null) != null || b.stretched != null) return false; return n.w == null && n.shape != null; };
  const widest = (b, w) => Math.max(0, w - b.m[1] - b.m[3]);
  // The height of a line in a field, rounded as Chrome rounds the font's (ascent and descent each on their own).
  const fieldLine = s => { const v = s['line-height'], px = s['font-size']; return (v == null || v === 'normal') && !ownFont(s, 'Xg') ? Math.round(px * 1.079) + Math.round(px * .251) : lineHeightOf(s); };
  const PRESSED = new Set(['button', 'submit', 'reset']), labelOf = el => el.value || (el.hasAttribute('value') ? ' ' : {submit: 'Submit', reset: 'Reset'}[el.type] ?? ' ');
  // Intrinsic size of replaced elements and controls (border box).
  function intrinsic(b) {
    const el = b.el, s = b.s;
    if (b.tag === '::marker') { const [w, h] = shapeSize(b.shape, s); return [w, h]; }
    if (b.tag === 'progress' || b.tag === 'meter') return [s['font-size'] * (b.tag === 'meter' ? 5 : 10), s['font-size']];
    if (b.tag === 'canvas' && !b.pic) return [parseFloat(el.style.width) || el.width, parseFloat(el.style.height) || el.height];
    if (b.tag === 'select') {
      let w = 0; for (const o of el.options) w = Math.max(w, textSize(o.text || ' ', s)[0]);
      return [w + 20 + hpb(b), lineHeightOf(s) + vpb(b)];
    }
    if (b.tag === 'input') {
      if (el.type === 'range') return [129, 16]; if (el.type === 'checkbox' || el.type === 'radio') return [13, 13];
      if (PRESSED.has(el.type)) return [textSize(labelOf(el), s)[0] + 12 + 4, lineHeightOf(s) + 4];
      return [Math.round(s['font-size'] * (.4593 * el.size + 1.74)) + hpb(b), fieldLine(s) + vpb(b)];
    }
    if (b.tag === 'textarea') return [Math.round(s['font-size'] * .4593 * el.cols) + 15 + hpb(b), fieldLine(s) * el.rows + vpb(b)];
    if (b.pic) {
      // The side without a size follows the other by the picture's shape (0 x 0 until it has loaded).
      const v = vectorOf(b), film = b.tag === 'video' ? el._natural() : b.tag === 'canvas' ? [el.width, el.height] : null, own = ratioOf(b), nw = film ? film[0] : v ? v.w ?? 300 : el.naturalWidth, nh = own && !(own.auto && nw) ? (nw || 1) / own.r : film ? film[1] : v ? v.h ?? (v.shape ? nw / v.shape : 150) : el.naturalHeight, ew = hpb(b), eh = vpb(b), declaredH = declared(b, 'height', null) ?? b.stretched;
      if (!nw || !nh) return [ew, eh]; if (v && !v.shape) return [nw + ew, nh + eh];
      const high = declaredH ?? clampH(b, nh + eh, null), wide = b.w ?? (declaredH == null && high === nh + eh ? nw + ew : (high - eh) * nw / nh + ew);
      return [(high - eh) * nw / nh + ew, clampH(b, (wide - ew) * nh / nw + eh, null)];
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
          let split = false; // the text was cut before this word: a line can break there
          for (const tok of wrap ? pieces(line, s['word-break']) : line.match(/ +|[^ ]+/g) || []) {
            if (tok[0] === ' ') out.push({space: tok.length, s, owners, wrap, keep: keepSpaces});
            else out.push({word: tok, s, owners, wrap, split});
            split = tok[0] !== ' ';
          }
        });
        continue;
      }
      if (it.float) note('JS_UI_CSS_UNSUPPORTED', 'float in an inline element (stands in the line)');
      if (it.display === 'inline' && !it.replaced) {
        edges(it, 0);
        const o = [...owners, it];
        const near = it.s.direction === 'rtl' ? 1 : 3, far = 4 - near;
        out.push({open: it, s: it.s, owners: o, w: it.m[near] + it.bd[near] + it.pd[near]});
        atomsOf(it.children.filter(inFlow), out, o);
        out.push({close: it, s: it.s, owners: o, w: it.m[far] + it.bd[far] + it.pd[far]});
        for (const c of it.children) if (!inFlow(c)) absolutes.push(c);
        continue;
      }
      out.push({box: it, s: it.s, owners});
    }
    return out;
  }
  let absolutes = [];
  // The atoms with brk where a line can break before a word or a box: as in one text over all the inline elements. top: the style around them.
  function broken(atoms, top) {
    const wraps = s => !/^(nowrap|pre)$/.test(s?.['white-space'] ?? 'normal'); let last = null, here = false;
    for (const a of atoms) {
      if (a.br) { last = null; here = false; continue; }
      if (a.open?.tag === 'wbr') here = wraps(a.owners.at(-2)?.s ?? top);
      if (a.space) { last = {space: true, wrap: a.wrap || !!last?.space && last.wrap}; here = false; continue; }
      if (!a.word && !a.box) continue;
      const wrap = a.word ? a.wrap : wraps(a.owners.at(-1)?.s ?? top), first = a.word ? a.word.codePointAt(0) : OBJECT;
      a.brk = here || !!last && (last.space ? last.wrap : wrap && last.wrap && (!!a.split || breaks(last.end, first, a.word ? a.s['word-break'] : undefined, last.end, last.earlier)));
      last = {wrap, end: a.word ? lastOf(a.word) : OBJECT, earlier: a.word?.charCodeAt(a.word.length - 2)}; here = false;
    }
    return atoms;
  }
  // overflow-wrap: a word wider than the line breaks at any character.
  const anywhere = s => /^(anywhere|break-word)$/.test(s['overflow-wrap'] ?? '') || s['word-break'] === 'break-word';
  const leastOf = (t, s, wrap) => wrap && (s['overflow-wrap'] === 'anywhere' || s['word-break'] === 'break-word') ? Math.max(...characters(t).map(c => wordWidth(c, s))) : wordWidth(t, s);
  const characters = t => { const out = []; for (const c of t) { if (out.length && (/^[\p{M}\u200d\u{1f3fb}-\u{1f3ff}]$/u.test(c) || out.at(-1).endsWith('\u200d'))) out[out.length - 1] += c; else out.push(c); } return out; };
  // The atoms of a line from left to right, where some of it goes from right to left (the Unicode bidi rules for whole words): each gets a level, odd
  // for right to left, and what is between two levels turns round.
  const LETTER = /\p{L}/u, NUMBER = /\p{Nd}/u, BACK = /[\u0590-\u08ff\ufb1d-\ufdff\ufe70-\ufeff]|[\ud802\ud803\ud83a\ud83b]/;
  const goesBack = t => BACK.test(t);
  function visual(l, container) {
    const base = container.s.direction === 'rtl' ? 1 : 0, atoms = l.atoms; if (!base && !atoms.some(a => a.word ? goesBack(a.word) : a.s?.direction === 'rtl' && !a.space)) return atoms;
    l.bidi = true; let strong = null, at = null;
    for (const a of atoms) {
      let e = base; const own = a.box ? a.owners : a.owners ?? []; for (const o of own) { const d = o.s.direction === 'rtl' ? 1 : 0; if (d !== e % 2) e++; }
      a.e = e; if (at !== e) { strong = e % 2 ? 'R' : 'L'; at = e; }
      const kind = !a.word ? null : LETTER.test(a.word) ? directionIn(a.word) === 'rtl' ? 'R' : 'L' : NUMBER.test(a.word) ? strong === 'L' ? 'L' : 'N' : null;
      if (kind === 'R' || kind === 'L') strong = kind; a.kind = kind;
    }
    const side = a => a.kind === 'L' ? 'L' : a.kind ? 'R' : null, up = {R: e => e % 2 ? e : e + 1, L: e => e % 2 ? e + 1 : e, N: e => e % 2 ? e + 1 : e + 2};
    for (let i = 0; i < atoms.length; i++) {
      const a = atoms[i]; if (a.kind) { a.level = up[a.kind](a.e); continue; }
      let p = i - 1, n = i + 1; while (p >= 0 && !atoms[p].kind && atoms[p].e === a.e) p--; while (n < atoms.length && !atoms[n].kind && atoms[n].e === a.e) n++;
      const of = o => o && o.e === a.e ? side(o) : a.e % 2 ? 'R' : 'L', q = of(atoms[p]), r = of(atoms[n]); a.level = q === r ? up[q](a.e) : a.e;
    }
    // Where an inline element begins and ends goes with what is in it.
    for (let i = atoms.length - 1; i >= 0; i--) if (atoms[i].open && atoms[i + 1] && !atoms[i + 1].close) atoms[i].level = atoms[i + 1].level; for (let i = 1; i < atoms.length; i++) if (atoms[i].close && !atoms[i - 1].open) atoms[i].level = atoms[i - 1].level;
    const out = [...atoms]; for (let v = Math.max(...atoms.map(a => a.level)); v > 0; v--) for (let i = 0; i < out.length; i++) if (out[i].level >= v) { let j = i; while (j < out.length && out[j].level >= v) j++; out.splice(i, j - i, ...out.slice(i, j).reverse()); i = j; }
    return out;
  }
  // Lays out inline atoms at (x, y) in width w; returns the height. measureOnly: the widest line without wrapping.
  function layoutInline(items, x, y, w, container, measureOnly) {
    const atoms = broken(atomsOf(items, [], []), container.s);
    if (pageFonts.used) atoms.forEach((a, i) => { const p = atoms[i - 1], n = atoms[i + 1]; if (a.space && p?.word && n?.word && p.s === a.s && n.s === a.s) { a.before = [...p.word].at(-1); a.after = [...n.word][0]; } });
    const lines = [], beside = !measureOnly && floats?.length > 0, lh = beside ? lineHeightOf(container.s) : 0; let line = null;
    // A line beside floats is as wide as they leave room where it starts (as if the lines over it were of the block's own height).
    const start = (at, atoms = [], wide = 0) => { line = {atoms, w: wide, room: w, left: 0, of: container}; if (beside) { line.at = line.y = at; roomFor(line); } lines.push(line); };
    const roomFor = l => { const [a, b] = besides(l.y, lh, x, w); l.left = a; l.room = w - a - b; }, next = () => beside ? line.y + lh : 0;
    // A word that has no room there goes under the floats.
    const under = need => { while (beside && line.room < w && line.room + .01 < need) { const to = Math.min(...floats.filter(f => f.y1 > line.y + .01).map(f => f.y1)); if (!(to < Infinity)) break; line.y = to; roomFor(line); } };
    start(y);
    const widthOf = a => {
      const ls = +a.s?.['letter-spacing'] || 0;
      if (a.word) return wordWidth(a.word, a.s);
      if (a.space) return (a.keep ? a.space : 1) * (spaceWidth(a.s, a.before, a.after) + ls);
      if (a.box) { if (a.bw == null) sizeAtomic(a.box, w); return a.box.mw; }
      return a.w || 0;
    };
    for (const a of atoms) {
      if (a.br) { line.br = a; start(next()); continue; }
      if (a.space && !a.keep && (!line.atoms.length || line.atoms[line.atoms.length - 1].space)) continue;
      a.aw = widthOf(a);
      if (a.close && !a.aw && !line.atoms.length && lines.at(-2)?.br) { lines.at(-2).atoms.push(a); continue; } // it ends with the line break before it
      if (!measureOnly && line.atoms.length && (a.word || a.box || a.close && a.aw > 0) && line.w + a.aw > line.room + 0.01) {
        // The new line starts at the last place a line can break: here, or before what this belongs to, with the inline boxes that start there.
        const l = line.atoms; let k = l.length; if (!a.brk) { k--; while (k > 0 && !l[k].brk) k--; }
        while (k > 0 && l[k - 1].open) k--;
        if (k > 0) {
          const moved = l.splice(k), wide = moved.reduce((n, o) => n + o.aw, 0); line.w -= wide;
          while (l.length && l[l.length - 1].space && !l[l.length - 1].keep) line.w -= l.pop().aw;
          start(next(), moved, wide);
        }
      }
      if (beside && (a.word || a.box)) under(line.w + a.aw);
      if (!measureOnly && a.word && a.wrap && line.w + a.aw > line.room + 0.01 && anywhere(a.s)) {
        const all = characters(a.word);
        for (let from = 0; from < all.length;) {
          let n = 0; while (from + n < all.length && line.w + wordWidth(all.slice(from, from + n + 1).join(''), a.s) <= line.room + 0.01) n++;
          if (n || line.atoms.every(o => o.open)) {
            const word = all.slice(from, from += Math.max(n, 1)).join(''), part = {...a, word, aw: wordWidth(word, a.s)};
            line.atoms.push(part); line.w += part.aw;
          }
          if (from < all.length) start(next());
        }
        continue;
      }
      line.atoms.push(a); line.w += a.aw;
    }
    for (const l of lines) while (l.atoms.length && l.atoms[l.atoms.length - 1].space && !l.atoms[l.atoms.length - 1].keep) l.w -= l.atoms.pop().aw;
    if (measureOnly) return Math.max(0, ...lines.map(l => l.w));
    let cy = y, first = null, last = null;
    const align = container.s['text-align'], over = container.s.direction === 'rtl' ? 'start' : 'end', logical = new Map();
    for (const l of lines) {
      if (!l.atoms.length && !l.br) continue;
      const stand = standLine(l, container), lh = stand.high; if (l.y > l.at) cy = Math.max(cy, l.y);
      if (!l.empty) { first ??= cy + stand.up; last = cy + stand.up; }
      const free = l.room - l.w, turned = container.s.direction === 'rtl'; // a line that is too long starts at its beginning, whatever its alignment
      let cx = x + l.left + (free < 0 ? turned ? free : 0 : align === 'center' ? free / 2 : align === 'right' || (align ?? 'start') === over ? free : 0);
      const from = runs.length; let order = 0; if (container.s.direction === 'rtl' || l.atoms.length) for (const a of l.atoms) logical.set(a, order++);
      for (const a of visual(l, container)) {
        if (a.box) {
          placeAtomic(a.box, cx + a.box.m[3], cy + stand.top(a.box) + a.box.m[0]);
        } else if (a.word || a.space) {
          const q = a.owners.at(-1) ?? container, th = textSize('Xg', a.s)[1];
          a.x = cx; a.y = cy + stand.top(q); a.h = th;
          if (a.word) runs.push({owner: a.owners[a.owners.length - 1] || container, s: a.s, x: a.x, y: a.y, w: a.aw, h: th, text: a.word, line: l, k: logical.get(a)});
          else runs.push({owner: a.owners[a.owners.length - 1] || container, s: a.s, x: a.x, y: a.y, w: a.aw, h: th, text: ' ', line: l, space: true, k: logical.get(a)});
        }
        // An inline box is as high as its own text with its padding and border, and its margin is outside it.
        for (const o of a.owners) {
          const f = (o.frags ??= new Map()); let r = f.get(l);
          if (!r) { const h = textSize('Xg', o.s)[1], top = cy + stand.top(o); r = {x0: Infinity, x1: -Infinity, y0: top - o.pd[0] - o.bd[0], y1: l.empty ? top : top + h + o.pd[2] + o.bd[2]}; f.set(l, r); fragLog.push([o, l]); }
          const back = o.s.direction === 'rtl', first = back ? a.close : a.open, end = back ? a.open : a.close;
          r.x0 = Math.min(r.x0, cx + (first === o ? o.m[3] : 0)); r.x1 = Math.max(r.x1, cx + a.aw - (end === o ? o.m[1] : 0));
        }
        cx += a.aw;
      }
      if (l.bidi) { const part = runs.splice(from).sort((a, b) => a.k - b.k); runs.push(...part); }
      cy += lh;
    }
    lineBases = [first, last];
    return cy - y;
  }
  // The floats of the block formatting context being laid out: {side, x0, x1, y0, y1} (margin boxes), null outside of one.
  let floats = null;
  // How far the floats reach into [x, x + w] from the left and the right, between y and y + h.
  function besides(y, h, x, w) {
    let a = 0, b = 0; for (const f of floats ?? []) if (f.y1 > y + .01 && f.y0 < y + Math.max(h, .1) - .01) { if (f.side === 'left') a = Math.max(a, f.x1 - x); else b = Math.max(b, x + w - f.x0); } return [Math.min(a, w), Math.min(b, w)];
  }
  const clearing = (side, y) => { for (const f of floats ?? []) if (side === 'both' || side === f.side || side === 'inline-start' && f.side === 'left' || side === 'inline-end' && f.side === 'right') y = Math.max(y, f.y1); return y; };
  function layFloat(b, x, y, w) {
    sizeAtomic(b, w); if (b.clear) y = clearing(b.clear, y); for (const f of floats) y = Math.max(y, f.y0); // not over one before it
    let a, c; for (;;) { [a, c] = besides(y, b.mh, x, w); if (a + c === 0 || b.mw <= w - a - c + .01) break; const to = Math.min(...floats.filter(f => f.y1 > y + .01).map(f => f.y1)); if (!(to < Infinity)) break; y = to; }
    const at = b.float === 'left' ? x + a : x + w - c - b.mw; floats.push({side: b.float, x0: at, x1: at + b.mw, y0: y, y1: y + b.mh}); layoutBlock(b, at, y, b.mw, b.w, b.h);
  }
  let lineBases = [null, null]; // where the first and the last line of the inline content just laid out stand
  // How the texts and boxes of a line stand: high: its height, up: its baseline from its top, top(o): the top of the text of an inline element
  // (or of the block around), or of a box's margin box, from the line's top.
  function standLine(l, container) {
    if (l.atoms.length && l.atoms.every(a => !a.box && !a.owners.length) && !l.br?.owners.length) { const t = standing(container.s), top = t.up - t.a; return {high: t.up + t.down, up: t.up, top: () => top}; } // only the text of the block itself
    const nodes = new Map(), main = {up: -Infinity, down: -Infinity}, groups = [main], dpr = win.devicePixelRatio || 1; // groups: what is aligned with the line's top or bottom, on a baseline of its own
    const put = (o, m, parent) => {
      const v = parent && o.s['vertical-align'], px = parent && parent.s['font-size']; let g = parent?.g ?? main, shift = parent?.shift ?? 0;
      if (v && v !== 'baseline') {
        if (v === 'top' || v === 'bottom') { groups.push(g = {up: -Infinity, down: -Infinity, side: v}); shift = 0; }
        else shift += v === 'sub' ? px / 5 + 1 / dpr : v === 'super' ? -(px / 3 + 1 / dpr) : v === 'text-top' ? m.up - parent.a : v === 'text-bottom' ? parent.h - parent.a - m.down
          : v === 'middle' ? (m.up - m.down - (textSize('Xg', parent.s)[4] ?? parent.s['font-size'] * .5453)) / 2 : -(len(v, lineHeightOf(o.s), o.s['font-size']) ?? 0);
      }
      g.up = Math.max(g.up, m.up - shift); g.down = Math.max(g.down, m.down + shift);
      const n = {...m, g, shift}; nodes.set(o, n); return n;
    };
    const root = put(container, standing(container.s), null), of = (owners, i = owners.length - 1) => i < 0 ? root : nodes.get(owners[i]) ?? put(owners[i], standing(owners[i].s), of(owners, i - 1));
    for (const a of l.atoms) {
      const parent = of(a.owners);
      if (a.box) { const b = a.box, block = inner(b.display) === 'block', cut = block && !b.replaced && b.tag !== 'button' && [b.s['overflow-x'], b.s['overflow-y']].some(v => v && v !== 'visible'), up = b.m[0] + ((cut ? null : baseOf(b, block)) ?? b.h + b.m[2]); put(b, {a: up, h: b.mh, up, down: b.mh - up, s: b.s}, parent); }
    }
    if (l.br) of(l.br.owners);
    let high = main.up + main.down;
    // The highest of them, when it is higher than the rest of the line, makes the line higher: away from the side it is aligned with.
    const most = groups.slice(1).reduce((a, g) => !a || g.up + g.down > a.up + a.down ? g : a, null), more = most ? most.up + most.down - high : 0; if (more > 0) { main[most.side === 'top' ? 'down' : 'up'] += more; high += more; }
    // A line of inline elements with nothing in them has no height.
    l.empty = !l.br && l.atoms.every(a => (a.open || a.close) && !a.w);
    return {high: l.empty ? 0 : high, up: main.up, top: o => { const n = nodes.get(o), g = n.g; return (g.side === 'top' ? g.up : g.side ? high - g.down : main.up) + n.shift - n.a; }};
  }
  // Where the text of a box stands, from the top of its border box: its first line, or its last. null: it has none.
  function baseOf(b, last) {
    const s = b.s;
    if (b.replaced) {
      if (b.tag === 'input' && ['checkbox', 'radio', 'range'].includes(b.el.type)) return b.h;
      if (b.tag !== 'input' && b.tag !== 'select') return null;
      const t = standing(s); return (b.h - t.h) / 2 + t.a;
    }
    if (!b.laid) contentHeight(b, b.w);
    const button = b.tag === 'button' && inner(b.display) === 'block', free = button ? b.h - vpb(b) - b.inside : 0; let v = last ? b.last : b.first; if (typeof v === 'function') v = v();
    if (v == null) { return inner(b.display) !== 'block' ? b.h : button ? b.h - b.bd[2] - b.pd[2] : null; }
    return b.bd[0] + b.pd[0] + (b.drop ?? 0) + v + (free > .01 ? free / 2 : 0);
  }
  let runs = [], fragLog = [];
  // Width of an atomic inline (inline-block, replaced) from its content: margin-box width in a.box.mw.
  // As wide as its content, within the room there is, but not narrower than its longest word.
  const shrunk = (b, room) => { const most = maxContent(b); return most <= room ? most : Math.min(most, Math.max(0, room, minWidth(b))); };
  function sizeAtomic(b, avail) {
    edges(b, avail);
    const of = avail < 1e6 ? avail : null; // a % has nothing to be of while the widest content is measured
    let w = declared(b, 'width', of); if (b.part === 'table') w = tables.widthOf(b, w, Math.max(0, avail - b.m[1] - b.m[3]));
    if (w == null) w = fluid(b) && avail < 1e6 ? widest(b, avail) : b.replaced ? intrinsic(b)[0] : shrunk(b, avail - b.m[1] - b.m[3]);
    w = clampW(b, w, of);
    b.w = w; b.mw = w + b.m[1] + b.m[3];
    let h = declared(b, 'height', null);
    if (h == null) h = b.replaced ? intrinsic(b)[1] : contentHeight(b, w);
    b.h = clampH(b, h, null); b.mh = b.h + b.m[0] + b.m[2];
  }
  function contentHeight(b, w) { const was = floats; floats = null; try { return contentTall(b, w); } finally { floats = was; } }
  function contentTall(b, w) {
    const save = runs.length, saveAbs = absolutes.length, saveFrags = fragLog.length;
    const h = inHeight(b, declared(b, 'height', null), () => layoutContent(b, 0, 0, w - hpb(b), true));
    runs.length = save; absolutes.length = saveAbs;
    for (const [o, l] of fragLog.splice(saveFrags)) o.frags.delete(l);
    b.inside = h; const shaped = b.s['aspect-ratio'] && !measuring ? ratioH(b, w) : null; return shaped != null ? b.s['overflow-x'] && b.s['overflow-x'] !== 'visible' ? shaped : Math.max(shaped, h + vpb(b)) : h + vpb(b);
  }
  let measuring = false; const naturalH = (b, w) => { const was = measuring; measuring = true; try { return contentHeight(b, w); } finally { measuring = was; } }; // without its aspect-ratio
  function placeAtomic(b, x, y) {
    b.x = x; b.y = y;
    if (!b.replaced) { const h = inHeight(b, declared(b, 'height', null), () => layoutContent(b, x + b.bd[3] + b.pd[3], y + b.bd[0] + b.pd[0], b.w - hpb(b))); b.inside = h; if ((b.s.height == null || b.s.height === 'auto') && !b.s['aspect-ratio']) b.h = clampH(b, h + vpb(b), null); }
    if (!b.anon) placed.set(b.el, b);
  }
  let placed = new Map();
  // A box that is missing in a table (display), with these children and the inherited style of b.
  const bare = b => b.anonStyle ??= {...b.s, ...Object.fromEntries(Object.keys(b.s).filter(p => p !== 'el' && p !== 'vars' && !INHERITED.has(p)).map(p => [p, null])), position: 'static', gone: b.s.gone};
  const tables = tabler({len, edges, hpb, vpb, declared, clampW, minWidth, maxContent, contentHeight, layoutBlock, baseOf, inFlow, later: c => absolutes.push(c), place: b => { if (!b.anon) placed.set(b.el, b); },
    anon: (b, display, children) => ({anon: true, el: b.el, s: {...bare(b), display}, display, part: partOf(display), pos: 'static', children, tag: '#anon', ws: b.s['white-space']}),
    borderOf: (s, side) => { const style = s['border-' + side + '-style'] || 'none'; return {style, w: style === 'none' || style === 'hidden' ? 0 : len(s['border-' + side + '-width'] ?? 'medium', null, s['font-size']) ?? 0, color: color(s['border-' + side + '-color'] ?? 'currentcolor', s.color) || s.color}; }});
  // max-content width (border box) of a box.
  function maxContent(b) { return b.text != null || b.part === 'table' ? contentWidth(b) : clampW(b, contentWidth(b), null); }
  function contentWidth(b) {
    if (b.text != null) return layoutInline([b], 0, 0, Infinity, {s: b.s}, true);
    edges(b, 0);
    if (b.part === 'table') return tables.widthOf(b, declared(b, 'width', null), null);
    const d = declared(b, 'width', null); if (d != null) return d;
    if (b.replaced) return intrinsic(b)[0];
    const kids = b.children.filter(inFlow);
    let w = 0;
    if (inner(b.display) === 'grid') return gridColumns(b, null).total + hpb(b);
    if (inner(b.display) === 'flex') {
      const row = !(b.s['flex-direction'] || 'row').startsWith('column');
      const gap = len(b.s['column-gap'], 0, b.s['font-size']) ?? 0;
      const items = flexItems(b);
      for (const it of items) { const iw = maxContent(it) + (it.m ? it.m[1] + it.m[3] : 0); w = row ? w + iw : Math.max(w, iw); }
      if (row && items.length > 1) w += gap * (items.length - 1);
    } else {
      let run = [], aside = 0; // aside: the floats, side by side with the text after them
      const flush = () => { if (run.length) w = Math.max(w, aside + layoutInline(run, 0, 0, Infinity, b, true)); run = []; };
      for (const c of kids) { if (isInline(c)) run.push(c); else if (c.float) { if (c.clear) aside = 0; edges(c, 0); aside += maxContent(c) + c.m[1] + c.m[3]; w = Math.max(w, aside); } else { flush(); edges(c, 0); w = Math.max(w, maxContent(c) + c.m[1] + c.m[3]); } }
      flush();
      const n = b.anon ? 0 : parseInt(b.s['column-count']) || 0; if (n > 1) { const gap = len(b.s['column-gap'] === 'normal' ? null : b.s['column-gap'], 0, b.s['font-size']) ?? b.s['font-size']; w = w * n + gap * (n - 1); }
    }
    return w + hpb(b);
  }
  function flexItems(b) {
    const out = []; let run = [];
    const flush = () => { if (run.some(r => r.text == null || r.text.trim())) out.push({anon: true, el: b.el, s: b.anonStyle ??= {...b.s, display: 'block', width: null, height: null, 'min-width': null, 'max-width': null, 'min-height': null, 'max-height': null, 'align-self': null, margin: null,
      ...Object.fromEntries(['margin', 'padding'].flatMap(p => SIDES.map(sd => [p + '-' + sd, '0']))), 'border-top-style': 'none', 'border-right-style': 'none', 'border-bottom-style': 'none', 'border-left-style': 'none',
      'background-color': null, 'background-image': null, 'box-shadow': null, 'flex-grow': '0', 'flex-shrink': '1', 'flex-basis': 'auto', opacity: null, position: 'static'}, display: 'block', pos: 'static', children: run, tag: '#anon'}); run = []; };
    for (const c of b.children) {
      if (!inFlow(c)) continue;
      if (c.text != null || c.br) { run.push(c); continue; }
      flush(); out.push(c);
    }
    flush();
    return out.some(i => i.s.order != null && !i.anon) ? out.map((i, k) => [i.anon ? 0 : parseInt(i.s.order) || 0, k, i]).sort((a, b) => a[0] - b[0] || a[1] - b[1]).map(i => i[2]) : out;
  }
  // Lays out a box's content at the content-box origin (x, y) with content width w; returns the content height.
  function layoutContent(b, x, y, w, measureOnly) {
    if (b.replaced) return 0;
    b.laid = true; b.first = b.last = null;
    const stands = (first, last) => { b.first ??= first == null ? null : first - y; if (last != null) b.last = last - y; };
    if (inner(b.display) === 'flex') return layoutFlex(b, x, y, w, measureOnly);
    if (inner(b.display) === 'grid') return layoutGrid(b, x, y, w, measureOnly);
    if (b.part === 'table') return tables.layout(b, x, y, w, within, measureOnly);
    const n = b.anon ? 0 : columnsOf(b, w); b.columns = null; if (n) return layoutColumns(b, x, y, w, n, measureOnly);
    if (b.flow && floats) return layoutFlow(b, x, y, w, stands);
    const was = floats; floats = []; try { const h = layoutFlow(b, x, y, w, stands); return Math.max(h, ...floats.map(f => f.y1 - y)); } finally { floats = was; }
  }
  // Text in columns: [how many, how wide, the gap], or null.
  function columnsOf(b, w) {
    const s = b.s, count = parseInt(s['column-count']) || 0, fs = s['font-size'], wide = s['column-width'] && s['column-width'] !== 'auto' ? len(s['column-width'], null, fs) : null; if (!count && !wide || !(w < 1e6)) return null;
    const gap = s['column-gap'] == null || s['column-gap'] === 'normal' ? fs : len(s['column-gap'], w, fs) ?? fs, fit = wide ? Math.max(1, Math.floor((w + gap) / (wide + gap))) : Infinity, n = Math.max(1, Math.min(count || Infinity, fit)); return [n, (w - gap * (n - 1)) / n, gap];
  }
  // The space under a block that is its last child's margin: a column does not end with it.
  const tail = b => { const c = b.children?.at(-1); return !b.replaced && c && c.text == null && !c.br && inFlow(c) && !isInline(c) && inner(b.display) === 'block' && !b.pd[2] && !b.bd[2] && (b.s.height ?? 'auto') === 'auto' ? Math.max(0, c.m[2]) + tail(c) : 0; };
  // Laid out as one column, then cut between lines (never one line of a paragraph alone: orphans and widows are 2) and between blocks that hold more than text; the pieces go to their columns after the layout (moveColumns).
  function layoutColumns(b, x, y, w, [n, wide, gap], measureOnly) {
    const from = runs.length, was = floats; floats = []; let all; try { all = layoutFlow(b, x, y, wide, () => {}); } finally { floats = was; }
    const units = new Map(), put = (key, y0, y1) => { const u = units.get(key); if (u) { u.y0 = Math.min(u.y0, y0); u.y1 = Math.max(u.y1, y1); } else units.set(key, {key, y0, y1}); }, lineOf = new Map(); for (const r of runs.slice(from)) (lineOf.get(r.line.of) ?? lineOf.set(r.line.of, new Set()).get(r.line.of)).add(r.line);
    const extent = l => { let y0 = Infinity, y1 = -Infinity; for (const a of l.atoms) if (a.box) { y0 = Math.min(y0, a.box.y - a.box.m[0]); y1 = Math.max(y1, a.box.y + a.box.h + a.box.m[2]); } else if (a.h) { y0 = Math.min(y0, a.y); y1 = Math.max(y1, a.y + a.h); } return [y0, y1]; };
    const parts = [], cut = b => { const own = [...lineOf.get(b) ?? []]; own.forEach((l, i) => { put(l, ...extent(l)); units.get(l).hold = i === 1 || i > 0 && i === own.length - 1; }); for (const c of b.children) { if (c.text != null || c.br || !inFlow(c) || isInline(c)) continue; if (!c.replaced && inner(c.display) === 'block' && !c.part && !/avoid/.test(c.s['break-inside'] ?? '') && !c.children.some(d => d.float)) { const from = units.size; cut(c); parts.push([c, from, units.size]); } else put(c, c.y - Math.max(0, c.m[0]), c.y + c.h - tail(c)); } }; cut(b);
    const list = [...units.values()].sort((a, b) => a.y0 - b.y0), groups = []; for (const u of list) { const g = groups.at(-1); if (u.hold && g) { g.y1 = Math.max(g.y1, u.y1); g.of.push(u); } else groups.push({y0: u.y0, y1: u.y1, of: [u]}); }
    const fill = high => { let k = 0, top = list[0]?.y0 ?? y, more = Infinity, tall = 0; for (const u of groups) { if (u.y1 - top > high + .01 && u.y0 > top) { more = Math.min(more, u.y1 - top - high); k++; top = u.y0; } for (const o of u.of) { o.k = k; o.top = top; } tall = Math.max(tall, u.y1 - (k ? top : y)); } return {k: k + 1, more, tall}; };
    const own = within != null && b.s['column-fill'] === 'auto' ? within : null; let high = own ?? Math.max(all / n, ...groups.map(u => u.y1 - u.y0)), r = fill(high); if (own == null) for (let i = 0; i < 500 && r.k > n && r.more < Infinity; i++) r = fill(high += r.more + .02);
    // A block that is cut goes with its pieces when they are all in one column; else it is around them.
    const keys = [...units.values()]; for (const p of parts) { const own = keys.slice(p[1], p[2]), u = own[0]; p.splice(1, 2, !u || own.some(v => v.k !== u.k) ? null : [u.k * (wide + gap), u.k ? y - u.top : 0]); }
    if (!measureOnly) b.columns = {moves: list.map(u => [u.key, u.k * (wide + gap), u.k ? y - u.top : 0]), parts, rules: Array.from({length: r.k - 1}, (_, i) => [x + (i + 1) * (wide + gap) - gap / 2, y, r.tall])}; return own ?? r.tall;
  }
  function moveColumns() {
    const lines = new Map(), whole = [], split = []; for (const b of placed.values()) if (b.columns) { for (const [k, dx, dy] of b.columns.moves) if (dx || dy) k.atoms ? lines.set(k, [dx, dy]) : whole.push([k, dx, dy]); split.push(...b.columns.parts); } if (!lines.size && !whole.length) return;
    for (const b of new Set([...placed.values(), ...fragLog.map(f => f[0])])) for (const r of b.textRuns ?? []) { const m = lines.get(r.line); if (m) { r.x += m[0]; r.y += m[1]; } }
    for (const [o, l] of fragLog) { const m = lines.get(l), r = m && o.frags.get(l); if (r) { r.x0 += m[0]; r.x1 += m[0]; r.y0 += m[1]; r.y1 += m[1]; } } for (const [l, [dx, dy]] of lines) for (const a of l.atoms) if (a.box) shift(a.box, dx, dy); for (const [c, dx, dy] of whole) shift(c, dx, dy);
    // The box of a block that was cut is around its pieces.
    for (const [p, by] of split) { if (by) { p.x += by[0]; p.y += by[1]; continue; } const r = [...(p.textRuns ?? []).map(t => [t.x, t.y, t.w, t.h]), ...p.children.filter(c => c.x != null).map(c => [c.x, c.y, c.w, c.h])]; if (!r.length) continue; const [x, y, w, h] = around(r), x0 = Math.min(...p.children.concat(p).filter(c => c.x != null).map(c => c.x), x); if (Math.abs(y - p.y) > p.h || x > p.x + p.w || x + w > p.x + p.w + 1) { p.x = Math.min(x0, x); p.y = y; p.w = Math.max(p.w, x + w - p.x); p.h = h; } }
  }
  // <legend> stands in the upper border of its <fieldset>.
  const legendOf = b => b.tag === 'fieldset' ? b.children.find(c => c.tag === 'legend' && inFlow(c) && !c.float && !isInline(c)) ?? null : null;
  function layoutFlow(b, x, y, w, stands) {
    let cy = y, run = [], prevMargin = 0; const legend = legendOf(b); b.raised = 0;
    if (legend) { edges(legend, w); const lw = declared(legend, 'width', w) ?? Math.min(maxContent(legend), Math.max(0, w - legend.m[1] - legend.m[3])); layoutBlock(legend, x, y - b.pd[0] - b.bd[0], w, lw); const high = legend.h + legend.m[0] + legend.m[2]; if (high > b.bd[0]) { b.raised = (high - b.bd[0]) / 2; cy += high - b.bd[0]; } }
    const flush = () => {
      if (!run.length) return;
      if (run.some(r => !(r.text != null && !r.text.trim() && (b.ws || 'normal') !== 'pre'))) { cy += prevMargin; prevMargin = 0; cy += layoutInline(run, x, cy, w, b); stands(...lineBases); }
      run = [];
    };
    for (const c of b.children) {
      if (c === legend) continue;
      if (!inFlow(c)) { c.staticPos = [x, cy + (run.length ? 0 : prevMargin), b.s.direction === 'rtl' && w]; absolutes.push(c); continue; }
      if (c.float) { layFloat(c, x, cy + prevMargin, w); continue; }
      if (isInline(c)) { run.push(c); continue; }
      flush();
      edges(c, w);
      let collapse = Math.max(prevMargin, c.m[0], 0) + Math.min(prevMargin, c.m[0], 0), left = 0, room = w;
      if (c.clear) collapse = Math.max(collapse, clearing(c.clear, -Infinity) - cy);
      c.flow = !c.replaced && !c.part && inner(c.display) === 'block' && c.display !== 'flow-root' && !/^(hidden|auto|scroll|clip)$/.test(c.s['overflow-x'] ?? '') && !c.s['column-count'] && !c.s['column-width'];
      if (!c.flow && floats.length) for (let k = 0; k < 50; k++) { // a box that holds its own floats stands beside these, or under them
        const [a, z] = besides(cy + collapse, 1, x, w), need = declared(c, 'width', w) ?? (c.replaced ? intrinsic(c)[0] : minWidth(c)); left = a; room = w - a - z; if (a + z === 0 || need + c.m[1] + c.m[3] <= room + .01) break;
        const to = Math.min(...floats.filter(f => f.y1 > cy + collapse + .01).map(f => f.y1)); if (!(to < Infinity)) break; collapse = to - cy; edges(c, w);
      }
      c.back = b.s.direction === 'rtl'; layoutBlock(c, x + left, cy + collapse - c.m[0], room);
      if (!c.replaced) { const f = b.first == null ? baseOf(c) : null, at = c.y - y, was = b.last; if (f != null) b.first = at + f; b.last = () => { const t = baseOf(c, true); return t != null ? at + t : typeof was === 'function' ? was() : was; }; }
      cy += collapse - c.m[0] + c.m[0] + c.h; prevMargin = c.m[2];
    }
    flush();
    return cy + prevMargin - y;
  }
  // A block-level box at margin-box origin (x, y) in available width w.
  function layoutBlock(b, x, y, w, forcedW, forcedH) {
    edges(b, w);
    let bw = forcedW ?? declared(b, 'width', w) ?? (b.pic && !fluid(b) ? intrinsic(b)[0] : null);
    const table = b.part === 'table', autoW = bw == null && !table;
    if (table) { bw = tables.widthOf(b, bw, clampW(b, w - b.m[1] - b.m[3], w)); edges(b, w); const least = declared(b, 'min-width', w); if (least > bw) bw = least; }
    if (autoW) bw = w - b.m[1] - b.m[3];
    if (!table && !(forcedW != null && (b.pos === 'absolute' || b.pos === 'fixed'))) bw = clampW(b, bw, w); // an absolute box is clamped before, by the box it stands in
    let mx = b.m[3];
    if (forcedW == null && (!autoW || bw < w - b.m[1] - b.m[3] - .001)) { // a width of its own, or one that max-width holds
      if (b.mAuto[1] && b.mAuto[3]) mx = (w - bw) / 2; else if (b.mAuto[3] || b.back && !b.mAuto[1]) mx = w - bw - b.m[1];
    }
    b.x = x + mx; b.y = y + b.m[0]; b.w = bw;
    let bh = forcedH ?? declared(b, 'height', null);
    // A min-height that is more than the content is a height the items fill and are centred in.
    if (bh == null && b.s['aspect-ratio'] && !b.replaced) { const h = ratioH(b, bw); if (h != null) bh = b.s['overflow-x'] && b.s['overflow-x'] !== 'visible' ? h : Math.max(h, naturalH(b, bw)); }
    if (bh == null && inner(b.display) !== 'block' && b.s['min-height'] != null) { const high = contentHeight(b, bw), least = clampH(b, high, null); if (least > high) bh = least; }
    const ch = b.replaced ? intrinsic(b)[1] - vpb(b) : inHeight(b, bh, () => layoutContent(b, b.x + b.bd[3] + b.pd[3], b.y + b.bd[0] + b.pd[0] + (b.drop ?? 0), bw - hpb(b)));
    b.inside = ch; if (bh == null || table) bh = ch + vpb(b);
    b.h = clampH(b, bh, null);
    if (b.columns) { b.columns.x = b.x; b.columns.y = b.y; }
    if (!b.anon) placed.set(b.el, b);
    return b;
  }
  const once = f => { let v; return () => v ??= f(); };
  function layoutFlex(b, x, y, w, measureOnly) {
    const s = b.s, dir = s['flex-direction'] || 'row', row = !dir.startsWith('column'), reverse = dir.endsWith('reverse'), wrap = /^wrap/.test(s['flex-wrap'] || ''), up = s['flex-wrap'] === 'wrap-reverse', back = s.direction === 'rtl'; // back: from right to left, the items are placed from the left and turned round
    const gap = len(row ? s['column-gap'] : s['row-gap'], w, s['font-size']) ?? 0, apart = len(row ? s['row-gap'] : s['column-gap'], w, s['font-size']) ?? 0;
    const items = flexItems(b);
    for (const c of b.children) if (!inFlow(c)) { c.staticPos = [x, y, back && w]; absolutes.push(c); }
    if (!measureOnly) b.anons = items.filter(i => i.anon);
    const high = b.anon ? null : within; // the content height, when the box has one: declared, stretched, between top and bottom
    const mainSize = row ? w : high, most = row || high != null || b.anon ? null : declared(b, 'max-height', null), limit = mainSize ?? (most == null ? Infinity : Math.max(0, most - vpb(b)));
    const alignOf = it => { const v = (it.s['align-self'] && it.s['align-self'] !== 'auto' ? it.s['align-self'] : s['align-items']) || 'stretch'; return v === 'first baseline' ? 'baseline' : v === 'last baseline' ? 'flex-end' : v === 'baseline' && !row ? 'flex-start' : v; };
    for (const it of items) {
      edges(it, w);
      const al = alignOf(it); let basis = it.s['flex-basis'];
      if (it.pic && row && !wrap && high != null && (al === 'stretch' || al === 'normal')) it.stretched = clampH(it, high - it.m[0] - it.m[2], null);
      if (basis === 'auto' || basis === 'content' || basis && mainSize == null && basis.endsWith('%')) basis = null;
      if (fluid(it) && w < 1e6 && !row) it.w = declared(it, 'width', w) ?? widest(it, w);
      const content = once(() => row ? (fluid(it) && w < 1e6 ? widest(it, w) : it.replaced ? intrinsic(it)[0] : maxContent(it)) : it.replaced ? intrinsic(it)[1] : contentHeight(it, declared(it, 'width', w) ?? (!wrap && w < 1e6 && (al === 'stretch' || al === 'normal') && !it.mAuto[1] && !it.mAuto[3] ? clampW(it, Math.max(0, w - it.m[1] - it.m[3]), w) : crossWidth(it, w)))), own = declared(it, row ? 'width' : 'height', row ? w : null);
      it.base = basis ? Math.max(row ? hpb(it) : vpb(it), (len(basis, mainSize, it.s['font-size']) ?? 0) + (it.s['box-sizing'] === 'border-box' ? 0 : row ? hpb(it) : vpb(it))) : own ?? content();
      it.grow = +(it.s['flex-grow'] ?? 0) || 0; it.shrink = it.s['flex-shrink'] == null ? 1 : +it.s['flex-shrink'];
      // The automatic minimum is what the content needs, but not more than the item's own size; a box that clips has none.
      const least = declared(it, row ? 'min-width' : 'min-height', row ? w : null), hides = it.s['overflow-x'] && it.s['overflow-x'] !== 'visible' && !it.anon, greatest = declared(it, row ? 'max-width' : 'max-height', row ? w : null) ?? Infinity;
      it.minMain = least ?? (hides ? 0 : Math.min(greatest, own ?? Infinity, row ? minContent(it) : content()));
      it.maxMain = greatest; it.hyp = Math.max(it.minMain, Math.min(greatest, it.base));
      it.mainM = row ? it.m[1] + it.m[3] : it.m[0] + it.m[2];
    }
    const lines = [];
    for (const it of items) {
      const l = lines[lines.length - 1], size = it.hyp + it.mainM;
      if (l && (!wrap || l.used + gap + size <= limit + .01)) { l.items.push(it); l.used += gap + size; } else lines.push({items: [it], used: size, cross: 0});
    }
    const main = mainSize ?? Math.min(limit, lines.reduce((a, l) => Math.max(a, l.used), 0));
    for (const l of lines) l.free = stretchLine(l, main, gap);
    // Cross sizes.
    for (const it of items) {
      if (row) { it.w = it.base; it.h = declared(it, 'height', null) ?? (it.replaced ? intrinsic(it)[1] : contentHeight(it, it.w)); it.h = clampH(it, it.h, null); }
      else { it.h = it.base; it.w = declared(it, 'width', w) ?? (fluid(it) && w < 1e6 ? widest(it, w) : it.replaced ? intrinsic(it)[0] : crossWidth(it, w)); it.w = clampW(it, it.w, w); }
    }
    const crossOf = it => row ? it.h + it.m[0] + it.m[2] : it.w + it.m[1] + it.m[3], whole = row ? high : w;
    for (const l of lines) l.cross = wrap || whole == null ? Math.max(0, ...l.items.map(crossOf)) : whole;
    // The items aligned by their baselines: the line is as high as they need.
    const stood = it => it.m[0] + (baseOf(it) ?? it.h), based = it => row && alignOf(it) === 'baseline' && !it.mAuto[0] && !it.mAuto[2];
    for (const l of lines) { const on = l.items.filter(based); if (!on.length) continue; l.up = Math.max(...on.map(stood)); if (wrap || whole == null) l.cross = Math.max(l.cross, l.up + Math.max(...on.map(it => crossOf(it) - stood(it)))); }
    const total = lines.reduce((a, l) => a + l.cross, 0) + apart * Math.max(0, lines.length - 1), cross = whole ?? total;
    // [before the first, more between two] of the free room along an axis.
    const share = (how, free, n) => how === 'center' ? [free / 2, 0] : how === 'flex-end' ? [free, 0] : free <= 0 ? [0, 0]
      : how === 'space-between' && n > 1 ? [0, free / (n - 1)] : how === 'space-around' ? [free / n / 2, free / n] : how === 'space-evenly' ? [free / (n + 1), free / (n + 1)] : [0, 0];
    // start, end, left and right are sides of the box; flex-start and flex-end turn round with the direction.
    const side = (how, turned) => how === 'start' || how === 'left' ? turned ? 'flex-end' : 'flex-start' : how === 'end' || how === 'right' ? turned ? 'flex-start' : 'flex-end' : how;
    const ac = side(s['align-content'] || 'normal', up), room = cross - total, [before, more] = wrap ? share(ac, room, lines.length) : [0, 0];
    if (wrap && room > 0 && (ac === 'normal' || ac === 'stretch')) for (const l of lines) l.cross += room / lines.length;
    const said = s['justify-content'] || 'flex-start', jc = side(back && row && /^(left|right)$/.test(said) ? said === 'left' ? 'right' : 'left' : said, reverse), [first, last] = row ? back ? [1, 3] : [3, 1] : [0, 2], [near, far] = row ? [0, 2] : back ? [1, 3] : [3, 1];
    let at = before;
    for (const l of lines) {
      const autos = l.items.reduce((a, it) => a + it.mAuto[first] + it.mAuto[last], 0), each = autos && l.free > 0 ? l.free / autos : 0, [start, between] = each ? [0, 0] : share(jc, l.free, l.items.length);
      const from = up ? cross - at - l.cross : at; let pos = start;
      for (const it of l.items) {
        const al = side(alignOf(it), false), own = it.s[row ? 'height' : 'width'], aside = it.mAuto[near] || it.mAuto[far];
        if ((al === 'stretch' || al === 'normal') && !aside && (own == null || own === 'auto') && (!it.replaced || it.pic || it.field)) { if (row) it.h = clampH(it, l.cross - it.m[0] - it.m[2], null); else it.w = clampW(it, l.cross - it.m[1] - it.m[3], w); }
        const turned = !up || aside ? al : al === 'flex-end' ? 'flex-start' : al === 'center' || al === 'baseline' ? al : 'flex-end';
        const off = from + (based(it) ? l.up - stood(it) : 0) + offset(turned, l.cross - crossOf(it), it.mAuto[near], it.mAuto[far]), size = it.base + it.mainM;
        pos += it.mAuto[reverse ? last : first] ? each : 0;
        const p = reverse ? main - pos - size : pos;
        it.at = row ? off : p; if (!measureOnly) layoutBlock(it, row ? x + (back ? main - p - size : p) : x + (back ? cross - off - crossOf(it) : off), row ? y + off : y + p, w, it.w, it.h);
        pos += size + (it.mAuto[reverse ? first : last] ? each : 0) + gap + between;
      }
      at += l.cross + apart + more;
    }
    // It stands where an item of its first (last) line does: one aligned by its baseline, else the first of them.
    const stands = it => it && it.at + stood(it);
    b.first = () => stands(row ? lines[0]?.items.find(based) ?? lines[0]?.items[0] : items[0]); b.last = () => stands(row ? lines.at(-1)?.items.find(based) ?? lines.at(-1)?.items[0] : items.at(-1));
    return row ? cross : main;
  }
  // The items of one line grow or shrink to its length (it.base becomes the size); returns the room that is left (less than 0: they stick out).
  function stretchLine(l, main, gap) {
    const gaps = gap * (l.items.length - 1), growing = l.used < main, room = main - gaps - l.items.reduce((a, it) => a + it.mainM, 0);
    let open = l.items.filter(it => { const f = growing ? it.grow : it.shrink; if (!f || (growing ? it.base > it.hyp : it.base < it.hyp)) { it.size = it.hyp; return false; } return true; });
    const rest = () => room - l.items.reduce((a, it) => a + (open.includes(it) ? it.base : it.size), 0), whole = rest();
    while (open.length) {
      let free = rest(); const sum = open.reduce((a, it) => a + (growing ? it.grow : it.shrink), 0); if (sum < 1 && Math.abs(whole * sum) < Math.abs(free)) free = whole * sum;
      const parts = growing ? sum : open.reduce((a, it) => a + it.shrink * it.base, 0); let off = 0;
      for (const it of open) { const want = parts > 0 && (growing ? free > 0 : free < 0) ? it.base + free * (growing ? it.grow : it.shrink * it.base) / parts : it.base; it.size = Math.max(it.minMain, Math.min(it.maxMain, want)); off += it.off = it.size - want; }
      open = Math.abs(off) < 1e-6 ? [] : open.filter(it => off > 0 ? it.off <= 0 : it.off >= 0);
    }
    let left = room; for (const it of l.items) { it.base = it.size; left -= it.size; }
    return Math.abs(left) < 1e-6 ? 0 : left;
  }
  // ---------- grid ----------
  // The items of a grid with the tracks they cover, and its columns in the content width w (null: as wide as the content wants, or with
  // small as narrow as it can be).
  function gridColumns(b, w, high = null, small = false) {
    const s = b.s, fs = s['font-size'], px = base => v => len(v, base, fs), gap = (p, base) => s[p] === 'normal' ? 0 : len(s[p], base, fs) ?? 0, cg = gap('column-gap', w), rg = gap('row-gap', high);
    const unknown = v => note('JS_UI_CSS_UNSUPPORTED', 'grid-template: ' + v + ' (laid out as auto)'), area = parseAreas(s['grid-template-areas']);
    const c = parseTracks(s['grid-template-columns'], w, cg, px(w), unknown), r = parseTracks(s['grid-template-rows'], high, rg, px(high), unknown);
    for (const [n, a] of area.areas) for (const [names, from, to] of [[r.names, a[0], a[2]], [c.names, a[1], a[3]]]) { names.set(n + '-start', [from, ...names.get(n + '-start') ?? []]); names.set(n + '-end', [to, ...names.get(n + '-end') ?? []]); }
    const columns = Math.max(c.tracks.length, area.columns), rows = Math.max(r.tracks.length, area.rows);
    const items = flexItems(b).map(it => { const v = p => it.anon ? null : it.s['grid-' + p]; return {it, column: lines(v('column-start'), v('column-end'), columns, c.names), row: lines(v('row-start'), v('row-end'), rows, r.names)}; });
    const g = place(items, rows, columns, s['grid-auto-flow'] ?? 'row');
    // Tracks outside the template repeat grid-auto-*, away from it on both sides.
    const full = (list, before, n, auto, base) => { const more = parseTracks(auto || 'auto', base, 0, px(base), unknown).tracks, m = more.length || 1; return Array.from({length: n}, (_, i) => ({...list[i - before] ?? more[(((i < before ? i - before : i - before - list.length) % m) + m) % m]})); };
    const cols = full(c.tracks, g.before.column, g.columns, s['grid-auto-columns'], w), lin = full(r.tracks, g.before.row, g.rows, s['grid-auto-rows'], high);
    for (const [fit, list, k] of [[c.fit, cols, 'column'], [r.fit, lin, 'row']]) if (fit) for (let i = fit[0]; i < fit[1]; i++) { const at = i + g.before[k]; if (!items.some(x => x[k].start <= at && x[k].start + x[k].span > at)) list[at].gone = true; }
    const outer = (it, v) => clampW(it, v, null) + it.m[1] + it.m[3];
    const wants = items.map(({it, column}) => {
      edges(it, 0); const own = declared(it, 'width', null), min = once(() => outer(it, own ?? minWidth(it))), clipped = it.s['overflow-x'] && it.s['overflow-x'] !== 'visible' && !it.anon;
      return {from: column.start, to: column.start + column.span, min, max: once(() => outer(it, own ?? maxContent(it))), least: () => own == null && clipped ? outer(it, 0) : min()};
    });
    const how = s['justify-content'] ?? 'normal', sized = sizeTracks(cols, wants, w, cg, how === 'normal' || how === 'stretch', small);
    return {items, rows: lin, rg, total: sized.total, columns: positions(cols, sized.sizes, sized.total, w, cg, how)};
  }
  function layoutGrid(b, x, y, w, measureOnly) {
    const s = b.s, back = s.direction === 'rtl', high = b.anon ? null : within, g = gridColumns(b, w, high), items = g.items;
    for (const c of b.children) if (!inFlow(c)) { c.staticPos = [x, y, back && w]; absolutes.push(c); }
    if (!measureOnly) b.anons = items.filter(i => i.it.anon).map(i => i.it);
    const own = (it, p, all) => { const v = it.anon ? null : it.s[p]; return ((v && v !== 'auto' ? v : s[all]) ?? 'normal').replace(/^(safe|unsafe|first|last)\s+/, ''); };
    const fills = (it, how) => how === 'stretch' || how === 'normal' && (!it.replaced || it.field);
    const was = within; within = null; // while the rows get their size, a height in % is not known
    const wants = items.map(i => {
      const it = i.it, [from] = g.columns[i.column.start], to = g.columns[i.column.start + i.column.span - 1][1], aw = to - from; edges(it, aw);
      const how = own(it, 'justify-self', 'justify-items'), room = aw - it.m[1] - it.m[3]; let iw = declared(it, 'width', aw);
      if (iw == null && it.replaced) { it.w = null; if (!fills(it, how)) iw = fluid(it) ? room : intrinsic(it)[0]; }
      iw ??= fills(it, how) && !it.mAuto[1] && !it.mAuto[3] ? room : Math.min(maxContent(it), Math.max(room, minWidth(it))); edges(it, aw);
      it.w = iw = clampW(it, Math.max(0, iw), aw); const dx = from + (back ? offset(how === 'left' ? 'right' : how === 'right' ? 'left' : how, room - iw, it.mAuto[1], it.mAuto[3]) : offset(how, room - iw, it.mAuto[3], it.mAuto[1])); Object.assign(i, {aw, iw, dx: back ? w - dx - iw - it.m[1] - it.m[3] : dx});
      const h = clampH(it, declared(it, 'height', null) ?? (it.replaced ? intrinsic(it)[1] : contentHeight(it, iw)), null), size = () => h + it.m[0] + it.m[2] + (i.lower ?? 0); i.h = it.h = h;
      return {from: i.row.start, to: i.row.start + i.row.span, min: size, max: size, least: size};
    });
    // The items of a row aligned by their baselines.
    const stood = it => it.m[0] + (baseOf(it) ?? it.h), on = items.filter(i => own(i.it, 'align-self', 'align-items') === 'baseline' && !i.it.mAuto[0] && !i.it.mAuto[2]);
    for (const i of on) i.lower = Math.max(...on.filter(o => o.row.start === i.row.start).map(o => stood(o.it))) - stood(i.it);
    const how = s['align-content'] ?? 'normal', sized = sizeTracks(g.rows, wants, high, g.rg, how === 'normal' || how === 'stretch', false);
    {
      const rows = positions(g.rows, sized.sizes, sized.total, high, g.rg, how);
      for (const i of items) {
        const it = i.it, [from] = rows[i.row.start], ah = rows[i.row.start + i.row.span - 1][1] - from, how = own(it, 'align-self', 'align-items'), room = ah - it.m[0] - it.m[2];
        const fixed = declared(it, 'height', ah), auto = it.mAuto[0] || it.mAuto[2], ih = clampH(it, fixed ?? (fills(it, how) && !auto ? Math.max(0, room) : i.h), ah);
        it.at = from + (i.lower ?? 0) + offset(how, room - ih, it.mAuto[0], it.mAuto[2]); it.h = ih; if (measureOnly) continue;
        within = ah; layoutBlock(it, x + i.dx, y + it.at, i.aw, i.iw, ih); within = null;
      }
    }
    const stands = (row, l = items.filter(i => i.row.start === row)) => { const i = l.find(i => on.includes(i)) ?? l.sort((a, b) => a.column.start - b.column.start)[0]; return i && i.it.at + stood(i.it); };
    b.first = () => stands(Math.min(...items.map(i => i.row.start))); b.last = () => stands(Math.max(...items.map(i => i.row.start)));
    within = was;
    return sized.total;
  }
  // How far into its area an item goes: auto margins take the free room before the alignment does.
  const offset = (how, free, before, after) => before || after ? Math.max(0, free) * (before ? after ? .5 : 1 : 0) : how === 'center' ? free / 2 : how === 'end' || how === 'flex-end' || how === 'self-end' || how === 'right' ? free : 0;
  // The narrowest a box can be without its content sticking out (border box).
  function minWidth(b) {
    edges(b, 0);
    if (b.part === 'table') return tables.widthOf(b, declared(b, 'width', null), 0);
    const own = declared(b, 'width', null); if (own != null) return clampW(b, own, null);
    if (b.replaced) return intrinsic(b)[0];
    const kind = inner(b.display), each = it => { const v = minWidth(it); return v + it.m[1] + it.m[3]; }; let w = 0;
    if (kind === 'grid') w = gridColumns(b, null, null, true).total;
    else if (kind === 'flex') {
      const l = flexItems(b).map(each);
      w = (b.s['flex-direction'] || 'row').startsWith('column') || /^wrap/.test(b.s['flex-wrap'] || '') ? Math.max(0, ...l) : l.reduce((a, v) => a + v, 0) + (len(b.s['column-gap'], 0, b.s['font-size']) ?? 0) * Math.max(0, l.length - 1);
    } else {
      let run = [];
      const flush = () => {
        const kept = absolutes.length; let line = 0, opened = 0; // opened: the inline boxes that start before the next word
        for (const a of broken(atomsOf(run, [], []), b.s)) {
          if (a.br || a.space && a.wrap) { line = opened = 0; continue; }
          if (a.brk) line = opened; opened = a.open ? opened + a.w : 0;
          line += a.word ? leastOf(a.word, a.s, a.wrap) : a.box ? each(a.box) : a.space ? a.space * wordWidth(' ', a.s) : a.w || 0; w = Math.max(w, line);
        }
        absolutes.length = kept; run = [];
      };
      for (const c of b.children) { if (!inFlow(c)) continue; if (isInline(c)) run.push(c); else { flush(); w = Math.max(w, each(c)); } }
      flush();
    }
    return clampW(b, w + hpb(b), null);
  }
  const crossWidth = (it, w) => Math.min(maxContent(it), w - (it.m ? it.m[1] + it.m[3] : 0));
  function minContent(b) {
    if (b.part === 'table') return minWidth(b);
    if (b.replaced) return declared(b, 'width', null) ?? intrinsic(b)[0];
    let m = 0;
    const walk = n => { if (n.text != null) { const wrap = !/^(nowrap|pre)$/.test(n.s['white-space'] ?? ''); for (const part of n.text.split(/\s+/)) for (const t of wrap ? pieces(transform(part, n.s), n.s['word-break']) : [transform(part, n.s)]) if (t) m = Math.max(m, leastOf(t, n.s, wrap)); return; } if (n.children) for (const c of n.children) if (inFlow(c)) walk(c); };
    walk(b);
    return Math.min(m + hpb(b), maxContent(b));
  }
  // Absolute and fixed boxes: their containing block is the nearest positioned ancestor's padding box (the viewport for fixed).
  function layoutAbsolute(b, cb) {
    edges(b, cb.w);
    const s = b.s, fs = s['font-size'];
    const L = len(s.left, cb.w, fs), R = len(s.right, cb.w, fs), T = len(s.top, cb.h, fs), B = len(s.bottom, cb.h, fs);
    let w = declared(b, 'width', cb.w);
    const own = b.pic || b.tag === 'input' || b.tag === 'select' || b.tag === 'textarea';
    if (w == null && own) w = fluid(b) ? widest(b, cb.w - (L ?? 0) - (R ?? 0)) : intrinsic(b)[0];
    if (b.part === 'table') w = tables.widthOf(b, w ?? (L != null && R != null ? cb.w - L - R - b.m[1] - b.m[3] : null), Math.max(0, cb.w - (L ?? 0) - (R ?? 0) - b.m[1] - b.m[3]));
    if (w == null) w = L != null && R != null ? cb.w - L - R - b.m[1] - b.m[3] : shrunk(b, cb.w - (L ?? 0) - (R ?? 0) - b.m[1] - b.m[3]);
    w = clampW(b, w, cb.w);
    if (L != null && R != null) { const free = cb.w - L - R - b.m[1] - b.m[3] - w; if (b.mAuto[1] && b.mAuto[3]) b.m[3] = Math.max(0, free / 2); else if (b.mAuto[3]) b.m[3] = free; }
    const left = b.m[3], x = L != null && !(R != null && s.direction !== 'ltr' && (b.el.parentElement && styles.get(b.el.parentElement)?.direction === 'rtl') && !b.mAuto[1] && !b.mAuto[3]) ? cb.x + L + left : R != null ? cb.x + cb.w - R - b.m[1] - w : b.staticPos?.[2] ? b.staticPos[0] + b.staticPos[2] - b.m[1] - w : (b.staticPos ? b.staticPos[0] : cb.x) + b.m[3];
    let h = declared(b, 'height', cb.h);
    if (own) b.w = w;
    const ch = own ? intrinsic(b)[1] : contentHeight(b, w);
    const fits = KEYWORD.test(s.height ?? '') && !/stretch|available/.test(s.height), shaped = h == null && !own ? ratioH(b, w) : null; if (h == null && shaped != null && !(T != null && B != null)) h = Math.max(shaped, 0);
    if (h == null) h = own || fits ? ch : T != null && B != null ? cb.h - T - B - b.m[0] - b.m[2] : ch;
    h = clampH(b, h, cb.h);
    if (T != null && B != null) { const free = cb.h - T - B - b.m[0] - b.m[2] - h; if (b.mAuto[0] && b.mAuto[2]) b.m[0] = Math.max(0, free / 2); else if (b.mAuto[0]) b.m[0] = free; }
    const up = b.m[0], y = T != null ? cb.y + T + b.m[0] : B != null ? cb.y + cb.h - B - b.m[2] - h : (b.staticPos ? b.staticPos[1] : cb.y) + b.m[0];
    edges(b, cb.w); layoutBlock(b, x - b.m[3], y - b.m[0], w + b.m[1] + b.m[3], w, h); // edges() again: an auto margin is 0 in it
  }

  // ---------- paint ----------
  const FAR = 100; // how far outside its clip a box can still be seen: shadows and outlines
  function paint(root, vw, vh) {
    let list = [], positioned = []; const hits = [];
    // clip: what clips b; outer: what clips the absolute boxes in b (an overflow box clips them only when it is positioned).
    // g: the transforms around b: m the exact matrix (null: none), drawn the one to draw with, tag what the items get, over the
    // clips of the spaces outside [x, y, w, h, ...matrix], clip what clips a fixed box. A group is a space of its own, made once and moved
    // whole: in it here, tag and over are those from the group on; from: the drawn matrix of the group, k its size, within the clip and g around it.
    // whole: b is drawn as a group, which has its opacity.
    const visit = (b, clip, outer, op, g, whole) => {
      if (b.text != null || b.br) return;
      const s = b.s, moved = whole ? null : transformOf(b);
      if (moved) {
        const here = g.here ? mul(g.here, moved) : moved, d = drawing(b.el, here), flat = !moved[1] && !moved[2] && moved[0] && moved[3];
        const over = clip && !flat ? [...g.over, [...clip.slice(0, 4), ...(g.tag ? g.tag.slice(0, 6) : [1, 0, 0, 1, 0, 0]), ...clip.slice(4)].map(R6)] : g.over;
        if (clip) { if (flat) { const p = back(moved, clip[0], clip[1]), q = back(moved, clip[0] + clip[2], clip[1] + clip[3]); const from = clip; clip = [Math.min(p[0], q[0]), Math.min(p[1], q[1]), Math.abs(q[0] - p[0]), Math.abs(q[1] - p[1])];
          for (let k = 4; k < from.length; k += 6) { const a = back(moved, from[k], from[k + 1]), e = back(moved, from[k] + from[k + 2], from[k + 1] + from[k + 3]); clip.push(Math.min(a[0], e[0]), Math.min(a[1], e[1]), Math.abs(e[0] - a[0]), Math.abs(e[1] - a[1]), from[k + 4] / Math.abs(moved[0]), from[k + 5] / Math.abs(moved[3])); } } else clip = null; }
        g = {m: g.m ? mul(g.m, moved) : moved, here, drawn: g.from ? mul(g.from, d.m) : d.m, tag: [...d.m, d.k].map(R6), over, clip, from: g.from, k: g.k, within: g.within}; outer = clip;
      }
      let snip = !whole && clipped(b) ? clipOf(b) : null;
      if (snip && game(b)) { note('JS_UI_CSS_UNSUPPORTED', 'clip-path of the WebGL canvas, or of an element around it (not applied)'); snip = null; }
      if (snip?.clip) { const c = snip.clip, and = v => v ? intersect(v, c) : c; clip = and(clip); outer = and(outer); g = {...g, clip: and(g.clip)}; }
      if (!whole && (filtered(b) || masked(b) || snip?.items) && group(b, clip, op, g, snip?.items && snip)) return;
      b.margin ??= b.m; b.m = g.m; grain = (g.tag ? g.tag[6] : 1) * g.k;
      const off = clip && b.x != null && b.display !== 'inline' && (b.x > clip[0] + clip[2] + FAR || b.y > clip[1] + clip[3] + FAR || b.x + b.w < clip[0] - FAR || b.y + b.h < clip[1] - FAR); // scrolled out: only what is in it can show
      const first = list.length, touch = (r, c) => { if (s['pointer-events'] !== 'none' && !s.inert) hits.push({el: b.el.host ?? b.el, r, clip: c, g}); };
      const tag = from => { if (g.tag) for (let k = from; k < list.length; k++) g.over.length ? list[k].push(g.tag, g.over) : list[k].push(g.tag); };
      const o = whole ? op : op * (s.opacity == null ? 1 : Math.max(0, Math.min(1, +s.opacity)));
      const visible = s.visibility !== 'hidden' && s.visibility !== 'collapse' && !off;
      if (b.x == null && b.display !== 'inline') return;
      // The WebGL2 canvas is drawn under the whole UI: what a browser paints before it is behind it.
      if (b.tag === 'canvas' && b.el._kind === 'webgl2') { cut = list.length; cutHits = hits.length; }
      const rect = b.part === 'table' ? [b.x, b.y + b.above, b.w, b.tall] : b.raised ? [b.x, b.y + b.raised, b.w, b.h - b.raised] : [b.x, b.y, b.w, b.h], empty = b.part === 'cell' && !b.half && s['empty-cells'] === 'hide' && !b.children.some(c => c.text == null || c.text.trim()), plain = empty || b.part === 'row' || b.part === 'group' || b.part === 'col'; // whose background is in the cells
      if (visible && behind(b) && b.display !== 'inline') {
        if (g.within) note('JS_UI_CSS_UNSUPPORTED', 'backdrop-filter in an element with a filter, a mask or a clip-path that is not a box (not drawn)');
        else if (op === 1 && !g.sealed) backdropOf(list, b, rect, clip, o); g = {...g, sealed: true}; // inside one with an opacity or a backdrop-filter Chrome shows only what is in that
      }
      if (b.part === 'cell' && visible && !empty) for (const u of b.under ?? []) under(list, u, rect, clip, o);
      if (plain && visible) touch(rect, clip); else if (visible && (b.display !== 'inline' || b.pic)) { const n = list.length; box(list, b.tag === 'canvas' && b.el._kind === 'webgl2' ? {...b, s: {...s, 'background-color': null, 'background-image': null}} : b, rect, clip, o); /* the canvas's own background is behind its picture too */ if (b.el === document.documentElement || b.el === document.body) for (let k = n; k < list.length; k++) list[k].root = true; if (b.el !== document.documentElement && b.el !== document.body) touch(rect, clip); }
      if (b.display === 'inline' && b.frags?.size && !b.el.pseudo && !boxes.has(b.el)) boxes.set(b.el, b);
      if (visible && b.display === 'inline' && b.frags) for (const r of b.frags.values()) {
        const fr = [r.x0, r.y0, r.x1 - r.x0, r.y1 - r.y0];
        box(list, b, fr, clip, o, true);
        touch(fr, clip);
      }
      if (b.mark && visible) mark(list, b, clip, o);
      if (b.columns && visible && s['column-rule-style'] && !/^(none|hidden)$/.test(s['column-rule-style'])) { const w = len(s['column-rule-width'] ?? 'medium', null, s['font-size']) ?? 0, c = color(s['column-rule-color'] ?? 'currentcolor', s.color); if (w > 0 && c) for (const [x, y, h] of b.columns.rules) list.push(['f', R2(x + b.x - b.columns.x - w / 2), R2(y + b.y - b.columns.y), R2(w), R2(h), 0, rgba(c, o), clip]); }
      if (b.svg) {
        vector(list, b, clip, visible ? o : 0, (g.tag ? g.tag[6] : 1) * g.k); const [x, y] = contentOfBox(b), free = s['overflow-x'] === 'visible';
        for (const [el, one] of b.shapes?.owners ?? []) { if (!s.inert) hits.push({el, r: free ? [-1e6, -1e6, 2e6, 2e6] : rect, clip, g, on: (u, v) => onShape(one, u - x, v - y)}); if (!boxes.has(el)) boxes.set(el, shapeRect(b, one, x, y)); }
      } else if (visible && b.replaced) control(list, b, clip, o);
      let inner = clip;
      // The overflow of <html> and <body> is the window's: it clips nothing here.
      if (b.el !== document.documentElement && b.el !== document.body && ((s['overflow-x'] && s['overflow-x'] !== 'visible') || (s['overflow-y'] && s['overflow-y'] !== 'visible'))) {
        const c = shownIn(b), all = [b.x + b.bd[3], b.y + b.bd[0], b.w - b.bd[1] - b.bd[3], b.h - b.bd[0] - b.bd[2]], radius = corners(s, b.w, b.h); // the corners are those of the box with its bars
        if (Array.isArray(radius) || radius > 0 && b.bd.some(v => v !== b.bd[0])) { inner = roundOff(all, within1(radius, b.bd), clip); if (b.sb?.some(v => v)) inner = intersect(inner, c); }
        else { const left = radius - b.bd[0]; if (left > 0) c.push(...all, left, left); inner = clip ? intersect(clip, c) : c; }
      }
      if (visible && b.sb && (b.sb[0] || b.sb[1])) scrolls.paint(b, list, clip, o, {fill: (x, y, w, h, c, r = 0) => list.push(['f', ...[x, y, w, h].map(R2), R2(r), rgba(c, o), clip]), sign: (kind, x, y, w, h, c) => sign(list, kind, x, y, w, h, c, clip, o), box: (s, r) => { const q = {el: pseudoOf(b.el, 'bar'), s, display: 'block', children: []}; edges(q, r[2]); box(list, q, r, clip, o); }});
      const forAbsolute = b.pos === 'static' && !moved && !whole && !filtered(b) ? outer : inner;
      for (const r of b.textRuns || []) if (r.s.visibility !== 'hidden' && !(inner && (r.y > inner[1] + inner[3] + FAR || r.y + r.h < inner[1] - FAR))) text(list, r, inner, o);
      tag(first);
      for (const c of [...b.children, ...(b.anons || [])]) {
        if (c.text != null || c.br || c.top) continue;
        const flow = c.pos === 'static' || c.pos == null;
        if (!flow || moves(c) || filtered(c) || masked(c) || clipped(c) || behind(c)) { positioned.push({b: c, clip: c.pos === 'fixed' ? g.clip : c.pos === 'absolute' ? forAbsolute : inner, op: o, g, z: flow ? 0 : parseInt(c.s['z-index']) || 0, order: positioned.length}); continue; }
        visit(c, inner, forAbsolute, o, g);
      }
      if (b.lines && visible) { const from = list.length, cutBy = /^(hidden|clip|auto|scroll)$/.test(s['overflow-x'] ?? '') ? roundOff(rect, corners(s, rect[2], rect[3]), clip) : clip; for (const [x, y, w, h, v] of b.lines) if (v.color[3] !== 0) list.push(['f', ...[x, y, w, h].map(R2), 0, rgba(v.color, o), cutBy]); tag(from); }
      if (visible && s['outline-style'] && s['outline-style'] !== 'none' && !gameOf(b.el) && b.el !== document.body) {
        const from = list.length; for (const q of b.display === 'inline' && b.frags ? [...b.frags.values()].map(f => [f.x0, f.y0, f.x1 - f.x0, f.y1 - f.y0]) : [rect]) outline(list, b, q, clip, o); tag(from);
      }
    };
    let cut = -1, cutHits = 0;
    // Positioned boxes after the flow content, by z-index (a stacking context each: the page, and every group).
    const stack = () => {
      for (let k = 0; k < positioned.length; k++) {
        const sorted = positioned.slice(k).sort((a, b) => a.z - b.z || a.order - b.order);
        positioned.length = k; positioned.push(...sorted);
        const p = positioned[k];
        visit(p.b, p.clip, p.clip, p.op, p.g);
      }
      positioned.length = 0;
    };
    // A box with a filter or a mask: ["G", effects, masks, opacity, what is in it, clip], drawn as one picture. In it nothing is clipped from
    // outside (a blur would show the cut), so a hit looks at that clip too. False: nothing to do to the picture.
    const group = (b, clip, op, g, cut) => {
      const s = b.s, game = b => b.tag === 'canvas' && b.el._kind === 'webgl2' || (b.children ?? []).some(game);
      if (b.x == null) return false;
      if (game(b)) { note('JS_UI_CSS_UNSUPPORTED', (filtered(b) ? 'filter' : 'mask') + ' of the WebGL canvas, or of an element around it (not applied)'); return false; }
      const fx = filtered(b) ? effects(b) : [], on = masked(b); if (!fx.length && !on && !cut) return false;
      const o = op * (s.opacity == null ? 1 : Math.max(0, Math.min(1, +s.opacity))), outside = [list, positioned]; list = []; positioned = [];
      visit(b, null, null, 1, {m: g.m, here: null, drawn: g.drawn, tag: null, over: [], clip: null, from: g.drawn, k: g.k * (g.tag ? g.tag[6] : 1), within: {clip, g, cut: cut && {lists: cut.lists, x: b.x, y: b.y}}}, true); stack();
      const items = list.filter(i => !i.root); let masks = [];
      if (on) {
        grain = (g.tag ? g.tag[6] : 1) * g.k; const images = splitTop(s['mask-image']), part = (p, k, initial) => { const l = splitTop(s['mask-' + p] ?? initial); return l[k % l.length].trim(); };
        masks = images.map((v, k) => {
          const l = [], box = part('clip', k, 'border-box'), e = SIDES.map((_, n) => /^(border-box|no-clip)$/.test(box) ? 0 : b.bd[n] + (box === 'content-box' ? b.pd[n] : 0)), how = part('composite', k, 'add'), r = [b.x + e[3], b.y + e[0], b.w - e[1] - e[3], b.h - e[0] - e[2]];
          if (v.trim() !== 'none') layer(l, b, v.trim(), k, [b.x, b.y, b.w, b.h], 0, box === 'no-clip' ? null : roundOff(r, within1(corners(s, b.w, b.h), e), null, 0), 1, 'mask');
          return [l, {add: 0, 'source-over': 0, subtract: 1, 'source-out': 1, intersect: 2, 'source-in': 2, exclude: 3, xor: 3}[how] ?? 0, part('mode', k, 'match-source') === 'luminance' ? 1 : 0];
        });
      }
      if (cut) { const l = []; cutout(l, b, cut.items, g.k * (g.tag ? g.tag[6] : 1)); masks.unshift([l, 2, 0]); }
      [list, positioned] = outside;
      if (items.length && o > 0) {
        const item = ['G', fx, masks, R2(o), items, clip]; if (g.tag) { item.push(g.tag); if (g.over.length) item.push(g.over); }
        list.push(item);
      }
      return true;
    };
    // An element in fullscreen is alone in the window, on black (its ::backdrop) where the game is not in it.
    const alone = document.fullscreenElement, on = alone && alone !== document.documentElement ? boxes.get(alone) : root;
    const game = b => b.tag === 'canvas' && b.el._kind === 'webgl2' || (b.children ?? []).some(game);
    if (on !== root && !(on && game(on))) list.push(['f', 0, 0, R2(vw), R2(vh), 0, [0, 0, 0, 1], null]);
    if (on) visit(on, null, null, 1, {m: null, here: null, drawn: null, tag: null, over: [], clip: null, from: null, k: 1}); stack();
    // The open modal dialogs over everything, each on its ::backdrop, which takes the pointer from what is behind it.
    for (const el of document._top) {
      const d = placed.get(el), back = d?.s.back; if (!d) continue; const g = {m: null, here: null, drawn: null, tag: null, over: [], clip: null, from: null, k: 1}; hits.push({el, r: [0, 0, vw, vh], clip: null, g});
      if (back && back.display !== 'none') visit({el: pseudoOf(el, 'backdrop'), s: {...back, inert: true, 'overflow-x': null}, display: 'block', pos: 'fixed', children: [], tag: '::backdrop', x: 0, y: 0, w: vw, h: vh, bd: [0, 0, 0, 0], pd: [0, 0, 0, 0], m: [0, 0, 0, 0]}, null, null, 1, g);
      visit(d, null, null, 1, g); stack();
    }
    if (cut >= 0) return {list: list.slice(cut), hits: hits.slice(cutHits)};
    // No WebGL2 canvas in the document: the engine still draws it under the UI; the page's own backgrounds would hide it.
    return {list: list.filter(i => !i.root), hits};
  }
  // The box of a shape in an <svg>, worked out when it is asked for.
  function shapeRect(b, one, x, y) { let r = null; const at = k => (r ??= shapeBox(one))[k]; return {m: b.m, s: styles.get(b.el), bd: [0, 0, 0, 0], pd: [0, 0, 0, 0], get x() { return x + at(0); }, get y() { return y + at(1); }, get w() { return at(2); }, get h() { return at(3); }}; }
  // A clip is [x, y, w, h] and, for each round box it is in, x, y, w, h and the two radii of its corners.
  const intersect = (a, b) => {
    const x = Math.max(a[0], b[0]), y = Math.max(a[1], b[1]), out = [x, y, Math.max(0, Math.min(a[0] + a[2], b[0] + b[2]) - x), Math.max(0, Math.min(a[1] + a[3], b[1] + b[3]) - y)];
    for (const l of [a, b]) for (let k = 4; k < l.length; k += 6) {
      const [rx, ry, rw, rh, cx, cy] = l.slice(k, k + 6); // one whose corners are all outside makes no difference
      if ((x < rx + cx || x + out[2] > rx + rw - cx) && (y < ry + cy || y + out[3] > ry + rh - cy)) out.push(rx, ry, rw, rh, cx, cy);
    }
    return out;
  };
  const inClip = (c, x, y) => {
    if (!inside(c, x, y)) return false;
    for (let k = 4; k < c.length; k += 6) { const u = Math.max(c[k] + c[k + 4] - x, x - c[k] - c[k + 2] + c[k + 4], 0) / c[k + 4], v = Math.max(c[k + 1] + c[k + 5] - y, y - c[k + 1] - c[k + 3] + c[k + 5], 0) / c[k + 5]; if (u * u + v * v > 1) return false; }
    return true;
  };
  const R2 = v => Math.round(v * 100) / 100, R6 = v => Math.round(v * 1e6) / 1e6;
  const rgba = (c, o) => [Math.round(c[0]), Math.round(c[1]), Math.round(c[2]), R2((c[3] ?? 1) * o)];
  // auto: the ring of a focused element as Chrome draws it, dark with a light edge.
  function outline(list, b, r, clip, o) {
    const s = b.s, fs = s['font-size'], auto = s['outline-style'] === 'auto', w = auto ? 2 : len(s['outline-width'] ?? 'medium', null, fs) ?? 0, c = /^(auto|invert)$/i.test(s['outline-color'] ?? 'auto') ? auto ? [16, 16, 16, 1] : s.color : color(s['outline-color'], s.color); if (!(w > 0) || !c || !(c[3] > 0)) return;
    const radius = s.native ? 2 : corners(s, r[2], r[3]), off = (len(s['outline-offset'] ?? '0', null, fs) ?? 0) + (auto ? (b.bd ?? []).length && b.bd.every(v => v >= 1) ? 0 : 1 : w);
    const ring = (e, k, col) => Array.isArray(radius) ? list.push(['B', R2(r[0] - e), R2(r[1] - e), R2(r[2] + 2 * e), R2(r[3] + 2 * e), Array(4).fill(R2(k)), Array(4).fill(rgba(col, o)), radius.map(v => R2(auto ? Math.max(3, v + e) : v > 0 ? Math.max(0, v + e) : 0)), clip]) : list.push(['F', R2(r[0] - e), R2(r[1] - e), R2(r[2] + 2 * e), R2(r[3] + 2 * e), R2(auto ? Math.max(3, radius + e) : radius > 0 ? Math.max(0, radius + e) : 0), R2(k), rgba(col, o), clip]);
    if (auto) ring(off + 1, 1, [255, 255, 255, 1]); ring(off, w, c);
  }
  function box(list, b, r, clip, o, inline) {
    const s = b.s, cur = s.color;
    const bg = color(s['background-color'] ?? 'transparent', cur);
    const radius = corners(s, r[2], r[3]), many = Array.isArray(radius), full = many ? 0 : radius, own = many ? roundOff(r, radius, clip, 1) : clip; // corners of their own: a clip cuts them
    const cast = shadows(s['box-shadow'], s), shadow = (d, q, rad) => { if (d.color[3] * o > 0) list.push(['s', ...q.map(R2), R2s(rad), R2(d.x), R2(d.y), R2(d.blur), R2(d.spread), rgba(d.color, o), d.inset ? 1 : 0, clip]); };
    for (let k = cast.length - 1; k >= 0; k--) if (!cast[k].inset) shadow(cast[k], r, radius);
    if (s.native) {
      const off = b.el.hasAttribute('disabled'), press = b.tag === 'button';
      list.push(['f', ...r.map(R2), 2, rgba(off ? press ? [217, 217, 217, .443] : [246, 246, 246, .676] : bg, o), clip], ['F', ...r.map(R2), 2, 1, rgba(off ? [118, 118, 118, press ? .25 : .3] : [118, 118, 118, 1], o), clip]); return;
    }
    if (bg && bg[3] > 0) list.push(['f', ...r.map(R2), R2(full), rgba(bg, o), own]);
    const img = s['background-image'];
    if (img && img !== 'none') { const l = splitTop(img); for (let k = l.length - 1; k >= 0; k--) if (l[k] !== 'none') layer(list, b, l[k], k, r, full, own, o); }
    if (cast.some(d => d.inset)) {
      const e = b.bd || [0, 0, 0, 0], q = [r[0] + e[3], r[1] + e[0], r[2] - e[1] - e[3], r[3] - e[0] - e[2]];
      for (let k = cast.length - 1; k >= 0; k--) if (cast[k].inset) shadow(cast[k], q, many || radius > 0 && e.some(v => v !== e[0]) ? within1(radius, e) : Math.max(0, radius - e[0]));
    }
    if (!inline || true) {
      const bw = b.bd || [0, 0, 0, 0];
      if (!b.half && bw.some(v => v > 0)) {
        const styles3 = SIDES.map(side => s['border-' + side + '-style']), flat = SIDES.map(side => color(s['border-' + side + '-color'] ?? 'currentcolor', cur) || cur);
        // groove, ridge and double are two borders, one in the other.
        if (!inline && /^(groove|ridge|double)$/.test(styles3[0]) && styles3.every(v => v === styles3[0]) && bw.every(v => v === bw[0]) && bw[0] >= (styles3[0] === 'double' ? 3 : 2)) {
          const v = styles3[0], a = v === 'double' ? Math.ceil(bw[0] / 3) : bw[0] / 2, at = bw[0] - a, ring = (e, how) => { const q = [r[0] + e, r[1] + e, r[2] - 2 * e, r[3] - 2 * e], c = SIDES.map((_, k) => rgba(shade(flat[k], how, k), o)), rad = eight(radius).map(x => R2(Math.max(0, x - e)));
            for (const one of gapped(b, r, clip)) list.push(['B', ...q.map(R2), Array(4).fill(R2(a)), c, rad, one]); };
          ring(0, v === 'groove' ? 'inset' : v === 'ridge' ? 'outset' : ''); ring(at, v === 'groove' ? 'outset' : v === 'ridge' ? 'inset' : ''); return;
        }
        const cols = flat.map((c, k) => shade(c, styles3[k], k));
        const uniform = bw.every(v => v === bw[0]) && cols.every(c => c.join() === cols[0].join());
        const mitred = bw.some((v, k) => v > 0 && bw[(k + 1) % 4] > 0 && cols[k].join() !== cols[(k + 1) % 4].join());
        if (b.raised != null && b.tag === 'fieldset' && legendOf(b)) for (const one of gapped(b, r, clip)) list.push(['B', ...r.map(R2), bw.map(R2), cols.map(c => rgba(c, o)), eight(radius).map(R2), one]);
        else if (full > 0 && uniform) list.push(['F', ...r.map(R2), R2(radius), R2(bw[0]), rgba(cols[0], o), clip]);
        else if (many || full > 0 || mitred) list.push(['B', ...r.map(R2), bw.map(R2), cols.map(c => rgba(c, o)), eight(radius).map(R2), clip]);
        else list.push(['b', ...r.map(R2), bw.map(R2), cols.map(c => rgba(c, o)), clip]);
      }
    }
  }
  // The colour of a side (0 top, 1 right, 2 bottom, 3 left) of a raised or sunken border.
  function shade(c, style, side) {
    if (style !== 'inset' && style !== 'outset' || !c) return c; const dark = (style === 'inset') === (side === 0 || side === 3), apart = (c, v) => (c[0] - v) ** 2 + (c[1] - v) ** 2 + (c[2] - v) ** 2;
    const times = (c, f) => { const v = Math.max(c[0], c[1], c[2]) / 255, k = f(v); return [...[0, 1, 2].map(i => Math.min(255, Math.floor(c[i] * k * 256 / 255))), c[3]]; };
    const light = c => c[0] || c[1] || c[2] ? times(c, v => Math.min(1, v + .33) / v) : [84, 84, 84, c[3]]; if (apart(c, 0) <= 3072) c = light(c); else if (dark) return times(c, v => Math.max(0, (v - .33) / v));
    return dark || apart(c, 255) <= 1200 ? c : light(c); // near black: both sides lighter; near white: no lighter
  }
  // The clips that leave out the <legend> in the upper border of a <fieldset>.
  function gapped(b, r, clip) {
    const l = b.tag === 'fieldset' && legendOf(b); if (!l) return [clip]; const y = r[1] + b.bd[0], x0 = l.x, x1 = l.x + l.w, cut = q => clip ? intersect(clip, q) : q; return [cut([r[0], r[1], Math.max(0, x0 - r[0]), y - r[1]]), cut([x1, r[1], Math.max(0, r[0] + r[2] - x1), y - r[1]]), cut([r[0], y, r[2], r[3] - b.bd[0]])];
  }
  // A small shape in a colour as a picture: the markers of lists and of <summary>.
  const shapeSize = (kind, s) => { const px = s['font-size'], a = Math.round(textSize('Xg', s)[2] ?? px * 1.079); if (kind.startsWith('disclosure')) return [px * .66, px * .66]; const d = Math.floor((Math.floor(a * 2 / 3) + 1) / 2); return [d, Math.floor(3 * (a - Math.floor(a * 2 / 3)) / 2) + d - a < 0 ? a - Math.floor(3 * (a - Math.floor(a * 2 / 3)) / 2) : d]; };
  const signs = new Map(), POINTS = {'disclosure-open': [[0, .07], [1, .07], [.5, .93]], 'disclosure-closed': [[0, 0], [.86, .5], [0, 1]],
    up: [[.4, 0], [.6, 0], [1, .8], [.93, 1], [.07, 1], [0, .8]], down: [[.4, 1], [.6, 1], [1, .2], [.93, 0], [.07, 0], [0, .2]], left: [[0, .4], [0, .6], [.8, 1], [1, .93], [1, .07], [.8, 0]], right: [[1, .4], [1, .6], [.2, 1], [0, .93], [0, .07], [.2, 0]],
    check: [[.244, .45], [.383, .605], [.731, .144], [.85, .256], [.394, .813], [.131, .556]]};
  function sign(list, kind, x, y, w, h, c, clip, o) {
    if (kind === 'square') { list.push(['f', ...[x, y, w, h].map(R2), 0, rgba(c, o), clip]); return; } if (kind === 'disc') { list.push(['f', ...[x, y, w, h].map(R2), R2(w / 2), rgba(c, o), clip]); return; } if (kind === 'circle') { list.push(['F', ...[x, y, w, h].map(R2), R2(w / 2), 1, rgba(c, o), clip]); return; }
    if (!image) return; sharp = Math.max(sharp, win.devicePixelRatio || 1); const q = sharp * grain, W = Math.max(1, Math.ceil(w * q)), H = Math.max(1, Math.ceil(h * q)), key = [kind, W, H, ...c].join(); let id = signs.get(key);
    if (!id) {
      if (signs.size > 200) { for (const i of signs.values()) image(i, 0, 0, null); signs.clear(); }
      const canvas = {width: W, height: H, _kind: '2d'}, ctx = new Context2D(canvas); ctx.fillStyle = `rgba(${Math.round(c[0])},${Math.round(c[1])},${Math.round(c[2])},${c[3]})`; ctx.scale(w * q, h * q); ctx.beginPath();
      for (const [i, [u, v]] of (POINTS[kind] ?? POINTS['disclosure-closed']).entries()) i ? ctx.lineTo(u, v) : ctx.moveTo(u, v); ctx.closePath(); ctx.fill(); signs.set(key, id = nextImage++); image(id, W, H, ctx.pixels());
    }
    list.push(['i', ...[x, y, W / q, H / q].map(R6), id, [0, 0, W, H], 0, R2(o), clip]);
  }
  // The marker of a list item, outside of its box.
  function mark(list, b, clip, o) {
    const m = b.mark, back = b.s.direction === 'rtl', s = b.s.mark ?? b.s, t = standing(s), a = Math.round(t.a), c = s.color, base = b.y + (baseOf(b) ?? b.bd[0] + b.pd[0] + t.up); if (!c) return;
    if (m.shape) { const third = Math.floor(a * 2 / 3), d = Math.floor((third + 1) / 2); if (m.shape.startsWith('disclosure')) { const k = s['font-size'] * .66; sign(list, m.shape, back ? b.x + b.w + k * .6 : b.x - k * 1.6, base - k, k, k, c, clip, o); } else sign(list, m.shape, back ? b.x + b.w + third + 8 - d : b.x - third - 8, base - a + Math.floor(3 * (a - third) / 2), d, d, c, clip, o); }
    else if (m.text) { const x = m.text.replace(/ $/, ''), w = wordWidth(x, s), gap = m.text.endsWith(' ') ? spaceWidth(s) : 0; text(list, {x: back ? b.x + b.w + gap : b.x - w - gap, y: base - t.a, w, h: t.h, text: x, s, back}, clip, o); }
  }
  // Chrome's controls turn dark where the accent colour would not stand out: the contrast of two opaque colours.
  const light = c => { const f = v => (v /= 255) <= .04045 ? v / 12.92 : ((v + .055) / 1.055) ** 2.4; return .2126 * f(c[0]) + .7152 * f(c[1]) + .0722 * f(c[2]); };
  const contrast = (a, b) => { const x = light(a), y = light(b); return (Math.max(x, y) + .05) / (Math.min(x, y) + .05); };
  const DARK = [59, 59, 59, 1], WHITE = [255, 255, 255, 1], TRACK = [239, 239, 239, 1], trackOf = accent => contrast(accent, TRACK) < 3 ? DARK : TRACK, tickOf = accent => contrast(accent, WHITE) < 3 ? DARK : WHITE;
  // <progress> and <meter>.
  function gauge(list, b, clip, o) {
    const el = b.el, r = [b.x, b.y, b.w, b.h], s = b.s, bar = b.tag === 'progress', own = s['background-color'] || s['background-image'] || SIDES.some(k => s['border-' + k + '-style']), accent = bar && s['accent-color'] && s['accent-color'] !== 'auto' ? color(s['accent-color'], s.color) : null;
    const high = bar ? Math.min(r[3], Math.max(6, r[3] / 2)) : r[3] / 2, y = r[1] + (r[3] - high) / 2, rad = high / 2; let part, c;
    if (bar) { part = el.position; c = accent ?? [0, 117, 255, 1]; if (part < 0) { restless = true; const k = now / 1500 % 1, w = r[2] / 4; part = 0; if (!own) track(); fill(r[0] + (r[2] + w) * k - w, w); return; } }
    else { const {min, max, value, low, high: up, optimum} = el, at = value < low ? 0 : value > up ? 2 : 1, best = optimum < low ? 0 : optimum > up ? 2 : 1, off = Math.abs(at - best); part = max > min ? (value - min) / (max - min) : 0; c = off === 0 ? [16, 124, 16, 1] : off === 1 ? [255, 185, 0, 1] : [216, 59, 1, 1]; }
    if (!own) track(); fill(r[0], r[2] * part);
    function edge(c) { list.push(['F', R2(r[0]), R2(y), R2(r[2]), R2(high), R2(rad), 1, rgba(c, o), clip]); }
    function track() { list.push(['f', R2(r[0]), R2(y), R2(r[2]), R2(high), R2(rad), rgba(accent ? trackOf(accent) : TRACK, o), clip]); if (!bar) edge([203, 203, 203, 1]); }
    function fill(x, w) { const q = own ? [r[0] + b.bd[3], r[1] + b.bd[0], r[2] - b.bd[1] - b.bd[3], r[3] - b.bd[0] - b.bd[2]] : bar ? [r[0], y, r[2], high] : [r[0] + 1, y + 1, r[2] - 2, high - 2], x0 = Math.max(x, q[0]), x1 = Math.min(x + w, q[0] + q[2]); if (x1 > x0) list.push(['f', R2(q[0]), R2(q[1]), R2(q[2]), R2(q[3]), own ? 0 : R2(rad), rgba(c, o), clip ? intersect(clip, [x0, q[1], x1 - x0, q[3]]) : [x0, q[1], x1 - x0, q[3]]]); if (bar && !own) edge([118, 118, 118, .5]); }
  }
  // The background of a row, a row group or a column, as far as it is in a cell (r).
  function under(list, b, r, clip, o) {
    const s = b.s, img = s['background-image'], bg = color(s['background-color'] ?? 'transparent', s.color); if (b.x == null) return;
    if (bg && bg[3] > 0) list.push(['f', ...r.map(R2), 0, rgba(bg, o), clip]);
    if (img && img !== 'none') { const l = splitTop(img), at = {el: b.el, s, bd: [0, 0, 0, 0], pd: [0, 0, 0, 0]}, cut = clip ? intersect(clip, r) : r; for (let k = l.length - 1; k >= 0; k--) if (l[k] !== 'none') layer(list, at, l[k], k, [b.x, b.y, b.w, b.h], 0, cut, o); }
  }
  // One background layer: an image or a gradient in tiles, over the box r.
  function layer(list, b, v, k, r, radius, clip, o, set = 'background') {
    const s = b.s, fs = s['font-size'], part = (p, initial) => { const l = splitTop(s[set + '-' + p] ?? initial); return l[k % l.length]; };
    const el = /^url\(/i.test(v) ? backdrop(v) : null; if (!el && /^url\(/i.test(v) || o <= 0) return;
    const e = b.bd || [0, 0, 0, 0], i = b.pd || [0, 0, 0, 0], from = part('origin', set === 'mask' ? 'border-box' : 'padding-box'), d = SIDES.map((_, n) => from === 'border-box' ? 0 : e[n] + (from === 'content-box' ? i[n] : 0));
    const size = sizeOf(part('size', 'auto')), at = placeOf(part('position', '0% 0%')), [rx, ry = rx] = {'repeat-x': ['repeat', 'no-repeat'], 'repeat-y': ['no-repeat', 'repeat']}[part('repeat', 'repeat')] ?? words(part('repeat', 'repeat'));
    const stops = g => g.stops.map(st => [R6(st[0]), ...rgba(st.slice(1), o)]);
    if (!el && size[0] === 'auto' && !size[1]?.match(/\d/) && at.join() === '0%,0%') { const g = gradient(v, s.color, r[2], r[3], fs); if (!g) return; if (!Array.isArray(g.dir)) { list.push(['g', ...r.map(R2), g.dir, stops(g).map(st => [R2(st[0]), ...st.slice(1)]), R2(radius), clip]); return; } }
    const q = [r[0] + d[3], r[1] + d[0], r[2] - d[1] - d[3], r[3] - d[0] - d[2]]; if (q[2] <= 0 || q[3] <= 0) return;
    let [nw, nh] = el?._vector ? concrete(el._vector.n, q[2], q[3]) : [el?.naturalWidth ?? q[2], el?.naturalHeight ?? q[3]], w, h, id = 0;
    if (size.length === 1) { const f = el ? size[0] === 'cover' ? Math.max(q[2] / nw, q[3] / nh) : Math.min(q[2] / nw, q[3] / nh) : 1; w = nw * f; h = nh * f; }
    else { w = len(size[0], q[2], fs); h = len(size[1], q[3], fs); if (w == null && h == null) { w = nw; h = nh; } else if (el) { w ??= h * nw / nh; h ??= w * nh / nw; } else { w ??= q[2]; h ??= q[3]; } }
    if (!(w > 0 && h > 0)) return;
    const number = () => id ||= imageOf(el);
    // Along one axis: the size, where the first tile is, the step (0: one tile) and the tiles that show.
    const axis = (how, size, start, room, p, a, z) => {
      if (how === 'round') size = room / Math.max(1, Math.round(room / size));
      let step = how === 'no-repeat' ? 0 : size, first = start + (len(p, room - size, fs) ?? 0);
      if (how === 'space') { const n = Math.floor(room / size); if (n > 1) { step = (room - size) / (n - 1); first = start; } else step = 0; }
      return {size, step, first, n: step ? [Math.ceil((a - first - size) / step + 1e-6), Math.floor((z - first) / step - 1e-6)] : first < z && first + size > a ? [0, 0] : [0, -1]};
    };
    const X = axis(rx, w, q[0], q[2], at[0], r[0], r[0] + r[2]), Y = axis(ry, h, q[1], q[3], at[1], r[1], r[1] + r[3]), n = (X.n[1] - X.n[0] + 1) * (Y.n[1] - Y.n[0] + 1); w = X.size; h = Y.size;
    if (X.n[1] < X.n[0] || Y.n[1] < Y.n[0]) return;
    const g = el ? null : gradient(v, s.color, w, h, fs), hard = g?.stops.some((st, k) => k && st[0] === g.stops[k - 1][0]), shaped = Array.isArray(g?.dir); if (!el && !g) return; // hard: lines, as sharp as the pixels
    if (el?._vector) [id, nw, nh] = sized(el, w, h);
    const x = X.first + X.n[0] * X.step, y = Y.first + Y.n[0] * Y.step, near = .01;
    const single = n === 1, covers = single && x <= r[0] + near && y <= r[1] + near && x + w >= r[0] + r[2] - near && y + h >= r[1] + r[3] - near;
    const clear = !radius || single && (x >= r[0] + radius && x + w <= r[0] + r[2] - radius || y >= r[1] + radius && y + h <= r[1] + r[3] - radius); // no tile reaches a round corner
    if (el && single && (clear || covers)) {
      const to = intersect([x, y, w, h], r), f = nw / w, u = nh / h;
      if (to[2] > 0 && to[3] > 0) list.push(['i', ...to.map(R2), number(), [(to[0] - x) * f, (to[1] - y) * u, to[2] * f, to[3] * u].map(R2), covers ? R2(radius) : 0, R2(o), clip]);
    } else if (n <= 16 && clear && !hard && !shaped) {
      const cut = clip ? intersect(clip, r) : r;
      for (let j = Y.n[0]; j <= Y.n[1]; j++) for (let t = X.n[0]; t <= X.n[1]; t++) { const to = [X.first + t * X.step, Y.first + j * Y.step, w, h].map(R2); list.push(el ? ['i', ...to, number(), [0, 0, nw, nh], 0, R2(o), cut] : ['g', ...to, g.dir, stops(g), 0, cut]); }
    } else list.push(['p', ...r.map(R2), el ? number() : shaped ? [g.dir.map(R6), g.stops.map(st => [R6(st[0]), ...rgba(st.slice(1), 1)])] : [g.dir, stops(g)], [x - r[0], y - r[1], w, h, X.step, Y.step].map(R6), R2(radius), el || shaped ? R2(o) : 1, clip]);
  }
  function text(list, run, clip, o) {
    const c = run.s.color; if (!c) return; if (run.back) run = {...run, text: '\u202b' + run.text + '\u202c'};
    const cast = shadows(run.s['text-shadow'], run.s), ls = +run.s['letter-spacing'] || 0, words = ls ? [run.text, R6(ls)] : run.text; // with letter-spacing: [text, spacing]
    for (let k = cast.length - 1; k >= 0; k--) { const d = cast[k]; if (d.color[3] * o > 0) list.push(['T', R2(run.x + d.x), R2(run.y + d.y), R2(run.w), R2(run.h), words, R2(run.s['font-size']), face(run.s, run.text), rgba(d.color, o), R2(d.blur), clip]); }
    if (c[3] === 0) return;
    list.push(['t', R2(run.x), R2(run.y), R2(run.w), R2(run.h), words, R2(run.s['font-size']), face(run.s, run.text), rgba(c, o), clip]);
  }
  function control(list, b, clip, o) {
    const el = b.el, s = b.s, r = [b.x, b.y, b.w, b.h];
    const accent = s['accent-color'] && s['accent-color'] !== 'auto' ? color(s['accent-color'], s.color) : [0, 117, 255, 1];
    if (b.tag === 'img' || b.tag === 'video' || b.tag === 'canvas' && b.pic) return picture(list, b, clip, o);
    if (b.tag === '::marker') { const [w] = shapeSize(b.shape, s), d = b.shape.startsWith('disclosure') ? w : Math.min(w, b.h); sign(list, b.shape, b.x, b.y, d, d, s.color, clip, o); return; }
    if (b.tag === 'progress' || b.tag === 'meter') return gauge(list, b, clip, o);
    if (b.tag === 'input' && el.type === 'range') {
      const min = parseFloat(el.min) || 0, max = el.max === '' ? 100 : parseFloat(el.max), v = parseFloat(el.value);
      const t = max > min ? (v - min) / (max - min) : 0, th = 16, cy = r[1] + r[3] / 2;
      const x0 = r[0] + th / 2, x1 = r[0] + r[2] - th / 2, xt = x0 + (x1 - x0) * t;
      const off = el.disabled, c = off ? [203, 203, 203, 1] : accent, bar = [R2(r[0] + 1), R2(cy - 4), R2(r[2] - 2), 8, 4], part = [r[0] + 1, cy - 4, Math.max(0, xt - r[0] - 1), 8];
      list.push(['f', ...bar, rgba(off ? [250, 250, 250, 1] : trackOf(accent), o), clip], ['f', ...bar, rgba(c, o), clip ? intersect(clip, part) : part.map(R2)], ['F', ...bar, 1, rgba([118, 118, 118, off ? .3 : .5], o), clip]);
      list.push(['f', R2(xt - 8), R2(cy - 8), 16, 16, 8, rgba(c, o), clip]);
      return;
    }
    if (b.tag === 'input' && (el.type === 'checkbox' || el.type === 'radio')) {
      const rad = el.type === 'radio' ? r[2] / 2 : 2, off = el.disabled, mark = off ? [255, 255, 255, .58] : tickOf(accent), full = off ? [118, 118, 118, .3] : accent;
      const disc = (d, c) => list.push(['f', R2(r[0] + d), R2(r[1] + d), R2(r[2] - 2 * d), R2(r[3] - 2 * d), R2(Math.max(0, rad - d)), rgba(c, o), clip]);
      if (off || !el.checked) { disc(0, off ? [245, 245, 245, .68] : WHITE); }
      if (el.checked && el.type === 'radio') { // a ring, a gap and a dot
        if (off) list.push(['F', ...r.map(R2), R2(rad), 1, rgba([118, 118, 118, .3], o), clip]); else { disc(0, accent); disc(1, mark); } disc(r[2] * .2, full);
      } else if (el.checked) {
        disc(0, full);
        sign(list, 'check', ...r, mark, clip, o);
      } else list.push(['F', ...r.map(R2), R2(rad), 1, rgba([118, 118, 118, off ? .3 : 1], o), clip]);
      return;
    }
    if (b.tag === 'select') {
      const opt = el.options[el.selectedIndex];
      const lh = lineHeightOf(s), th = textSize('Xg', s)[1];
      if (opt) list.push(['t', R2(b.x + b.bd[3] + b.pd[3]), R2(b.y + (b.h - th) / 2), R2(b.w - 20), R2(th), opt.text || ' ', R2(s['font-size']), face(s, opt.text), rgba(s.color, o), clip]);
      list.push(['t', R2(b.x + b.w - 16), R2(b.y + (b.h - th) / 2), 12, R2(th), '▾', R2(s['font-size']), face(s, '▾'), rgba(s.color, o), clip]);
      void lh;
      return;
    }
    if (b.tag === 'input' && PRESSED.has(el.type)) {
      const th = textSize('Xg', s)[1], label = labelOf(el), tw = textSize(label, s)[0];
      list.push(['f', ...r.map(R2), 2, rgba([239, 239, 239, 1], o), clip]);
      list.push(['F', ...r.map(R2), 2, 1, rgba([118, 118, 118, 1], o), clip]);
      list.push(['t', R2(b.x + (b.w - tw) / 2), R2(b.y + (b.h - th) / 2), R2(tw), R2(th), label, R2(s['font-size']), face(s, label), rgba([0, 0, 0, 1], o), clip]);
      return;
    }
    if (b.field) {
      const within = v => v && clip ? intersect(clip, v) : v ?? clip;
      edit.paint(el, {fill: (x, y, w, h, c, view, rad = 0) => list.push(['f', R2(x), R2(y), R2(w), R2(h), rad, rgba(c, o), within(view)]),
        text: (x, y, t, w, c, view) => text(list, {x, y, w, h: textSize('Xg', s)[1], text: t, s: c === s.color ? s : {...s, color: c}}, within(view), o)},
      {hint: s.hint ?? s, picked: s.picked ? {color: s.picked.color, background: color(s.picked['background-color'] ?? 'transparent', s.picked.color)} : {color: [255, 255, 255, 1], background: [51, 103, 209, 1]},
        caretColor: s['caret-color'] && s['caret-color'] !== 'auto' ? color(s['caret-color'], s.color) ?? s.color : s.color});
      return;
    }
    if (b.tag === 'input') { // a kind that cannot be edited here
      const th = textSize('Xg', s)[1];
      if (el.value) list.push(['t', R2(b.x + 3), R2(b.y + (b.h - th) / 2), R2(b.w - 6), R2(th), String(el.value), R2(s['font-size']), face(s, String(el.value)), rgba(s.color, o), [b.x + 2, b.y, b.w - 4, b.h]]);
    }
  }

  // ---------- text fields (edit.js) ----------
  const prefixes = (t, s) => { const out = [0]; let k = 0; for (const c of t) { k += c.length; const x = textSize(t.slice(0, k), s)[0]; while (out.length <= k) out.push(x); } return out; };
  const edit = editor({document, win, note, textInput, clipboard: clipboard ?? {held: '', read() { return this.held; }, write(t) { this.held = t; }},
    box: el => { const b = boxes.get(el); return b?.x != null && b.field ? b : null; }, height: fieldLine, rest: s => textSize('Xg', s)[1], font: ownFont, click: el => click(el, {clientX: 0, clientY: 0}, 0),
    advances: (t, s) => { if (!t) return [0]; if (!advances) return prefixes(t, s); const dpr = win.devicePixelRatio || 1, out = [0];
      for (let k = 0; k < t.length; k += 4000) { const l = advances(t.slice(k, k + 4000), Math.min(256, Math.max(1, s['font-size'] * dpr)), s['font-weight'], ownFont(s, t)), x = out.at(-1); if (!l) return prefixes(t, s); for (const v of l.split(',')) out.push(x + v / dpr); }
      return out; }});
  const scrolls = scroller({document, note, len, color, easing, words, back, extent, roll, box: el => boxes.get(el), style: el => styles.get(el), ratio: () => win.devicePixelRatio, touched: () => { rolled = true; }, contains: (a, b) => a.contains(b)});
  const shownIn = b => [b.x + b.bd[3], b.y + b.bd[0], b.w - b.bd[1] - b.bd[3] - (b.sb?.[0] ?? 0), b.h - b.bd[0] - b.bd[2] - (b.sb?.[1] ?? 0)];
  // Whether an element is shown now, for the focus: with what the page just changed.
  function fresh(el) {
    const line = []; for (let n = el; n && n.nodeType === 1; n = n.parentNode) line.unshift(n); if (line[0] !== document.documentElement) return null;
    styles ??= new Map(); computeStyles(rules(), line); return styles.get(el);
  }
  const visibleNow = s => !!s && !s.gone && s.visibility !== 'hidden' && s.visibility !== 'collapse';
  document._shown = el => visibleNow(fresh(el));
  let settled = false; // [autofocus] was looked at
  function focusFrame() {
    const el = document.activeElement;
    if (el !== document.body) { if (!visibleNow(styles?.get(el)) || el.hasAttribute('disabled')) document._focus(document.body); }
    else if (!settled) document.querySelector('[autofocus]')?.focus();
    settled = true;
  }
  const Area = win.HTMLTextAreaElement?.prototype;
  if (Area) for (const [name, d] of Object.entries({scrollTop: {get() { return edit.scrollTop(this); }, set(v) { edit.scrollTop(this, v); }}, scrollHeight: {get() { return edit.scrollHeight(this); }}})) Object.defineProperty(Area, name, {...d, configurable: true});

  // ---------- one frame ----------
  let listed = false; // whether the last frame had an open select list
  let hover = new Set(), active = new Set(), hits = [], boxes = new Map(), last = null, popup = null, styles = null, laid = [], laying = false;
  // What the last layout was made from; the page is laid out again when that changed (tree.version counts what a script changes, dirty is
  // for what the pointer and the keys change) or while something moves by itself (restless). A box that only scrolled is moved and drawn.
  let kept = null, rolled = false, dirty = true, restless = false, worked = true;
  const madeOf = () => [win.innerWidth, win.innerHeight, win.devicePixelRatio, tree.version, rules(), pageFonts.version, document._full.length, document._top.length];
  function layout() {
    const from = madeOf(), same = kept && !dirty && !restless && !ended.length && !scripted.any() && !isField(document.activeElement) && from.every((v, i) => v === kept.from[i]);
    if (same && !rolled) return globalThis.__uiCheck ? checked(kept.out) : kept.out; laying = worked = true;
    try {
      if (same) { rolled = false; for (const [b, dx, dy] of stuck) shift(b, -dx, -dy); scrolls.apply(placed.values()); stick(kept.root, kept.view); kept.out = paint(kept.root, laid[0], laid[1]); return globalThis.__uiCheck ? checked(kept.out) : kept.out; }
      dirty = rolled = restless = false; const out = layoutPage(); kept = basis ? {from, out, ...basis} : null; return out;
    } finally { laying = false; }
  }
  // For the tests: what was kept must be what a new layout gives.
  function checked(out) { const was = JSON.stringify(out.list), now = layoutPage(); const is = JSON.stringify(now.list); if (is !== was) { let i = 0; while (is[i] === was[i]) i++; throw Error(`JS_UI_KEPT: a change was missed: kept ...${was.slice(Math.max(0, i - 60), i + 40)}, now ...${is.slice(Math.max(0, i - 60), i + 40)}`); } kept = {...kept, ...basis, out: now}; return now; }
  let basis = null, stuck = [];
  let owners = new Map(); // the boxes with text of their own
  function layoutPage() {
    const vw = win.innerWidth, vh = win.innerHeight; laid = [vw, vh, tree.version];
    styles = computeStyles(rules());
    const viewport = {x: 0, y: 0, w: vw, h: vh}; let root; basis = null;
    // Again when a box that scrolls needs other bars than it had: they take room.
    for (let turn = 0; turn < 5; turn++) { root = place1(vw, vh, viewport); if (!root) return {list: [], hits: []}; if (!scrolls.settle(placed.values(), !turn)) break; }
    scrolls.apply(placed.values()); stick(root, viewport);
    if (root.h > vh + 1 && ![document.documentElement, document.body].some(e => /hidden|clip/.test(styles.get(e)?.['overflow-y'] ?? ''))) note('JS_UI_SCROLL_UNSUPPORTED', 'the page is higher than the window (the page itself does not scroll here: put it in an element with overflow: auto)');
    boxes = placed; basis = {root, view: viewport};
    return paint(root, vw, vh);
  }
  function place1(vw, vh, viewport) {
    const root = build(document.documentElement, styles, null);
    runs = []; absolutes = []; placed = new Map(); fragLog = []; stood = new Map();
    if (!root) return null;
    root.pos = 'relative';
    edges(root, vw); within = vh;
    layoutBlock(root, 0, 0, vw); within = null;
    // Absolutes, outermost first; each one's containing block is its nearest positioned ancestor (or the viewport).
    const inlines = new Map(); let seen = 0;
    const inlineOf = el => { for (; seen < fragLog.length; seen++) inlines.set(fragLog[seen][0].el, fragLog[seen][0]); return inlines.get(el); };
    const insideOf = b => { const [x, y, w, h] = around(partsOf(b)); return {x: x + b.bd[3], y: y + b.bd[0], w: w - b.bd[1] - b.bd[3] - (b.sb?.[0] ?? 0), h: h - b.bd[0] - b.bd[2] - (b.sb?.[1] ?? 0)}; };
    for (let k = 0; k < absolutes.length; k++) {
      const b = absolutes[k];
      let cb = viewport;
      if (b.el !== document.fullscreenElement && !b.top) for (let a = b.el.parentElement; a; a = a.parentElement) {
        const ab = placed.get(a) ?? inlineOf(a); if (!ab || b.pos === 'fixed' && !holds(ab)) continue;
        if (ab.pos !== 'static' || holds(ab) || a === document.documentElement) { cb = a === document.documentElement ? viewport : insideOf(ab); b.within = ab; break; }
      }
      layoutAbsolute(b, cb);
    }
    // In a line with words from right to left: words that stand together, in the order they are read, are one text, which the text drawing puts in order.
    const woven = parts => {
      while (parts.length && parts.at(-1).space) parts.pop(); if (!parts.length) return [];
      const x0 = Math.min(...parts.map(r => r.x)), x1 = Math.max(...parts.map(r => r.x + r.w)), sum = parts.reduce((a, r) => a + r.w, 0);
      if (Math.abs(x1 - x0 - sum) < .5) return [{...parts[0], x: x0, w: x1 - x0, text: parts.map(r => r.text).join(''), back: parts[0].owner.s.direction === 'rtl'}];
      const out = []; for (const r of parts) { const p = out.at(-1), last = p?.at(-1); if (p && (Math.abs(last.x + last.w - r.x) < .5 || Math.abs(r.x + r.w - last.x) < .5) && (p.length < 2 || (r.x > last.x) === (last.x > p.at(-2).x))) p.push(r); else if (!r.space) out.push([r]); }
      return out.flatMap(woven);
    };
    // Text runs belong to the box that owns their line (merged per line and style).
    const byOwner = owners = new Map();
    for (const r of runs) { const o = r.owner; (byOwner.get(o) || byOwner.set(o, []).get(o)).push(r); }
    for (const [o, list] of byOwner) {
      const merged = [];
      for (const r of list) {
        const p = merged[merged.length - 1];
        if (r.line.bidi) { if (p && p.line === r.line && p.s === r.s) p.parts.push(r); else if (!r.space) merged.push({...r, parts: [r]}); continue; }
        if (p && p.line === r.line && p.s === r.s && Math.abs(p.x + p.w - r.x) < 0.5) { p.text += r.text; p.w = r.x + r.w - p.x; continue; }
        if (r.space) continue;
        merged.push({...r});
      }
      for (const m of merged) m.text = m.text.replace(/ +$/, '');
      o.textRuns = merged.flatMap(m => m.parts ? woven(m.parts) : m.text ? [m] : []);
    }
    // A button higher than what is in it has it in the middle.
    for (const b of placed.values()) if (b.tag === 'button' && inner(b.display) === 'block') { const free = b.h - vpb(b) - b.inside; if (free > .01) { shift(b, 0, free / 2); b.y -= free / 2; } }
    moveColumns();
    // Relative offsets move a box and its content (with the text runs above).
    for (const b of [...placed.values(), ...new Set(fragLog.map(f => f[0]))]) if (b.pos === 'relative' && b !== root && !b.sticky) {
      const fs = b.s['font-size'], dx = len(b.s.left, 0, fs) ?? -(len(b.s.right, 0, fs) ?? 0), dy = len(b.s.top, 0, fs) ?? -(len(b.s.bottom, 0, fs) ?? 0);
      if (dx || dy) shift(b, dx, dy);
    }
    return root;
  }
  // position: sticky keeps a box that would be outside in the window (or in the box around that scrolls or clips, inside its padding), as far as its parent goes.
  function stick(root, viewport) {
    stuck = [];
    for (const b of placed.values()) if (b.sticky && b.x != null) {
      let port = viewport, a = b.el.parentElement; for (let e = a; e; e = e.parentElement) { const q = placed.get(e); if (q && e !== document.body && e !== document.documentElement && q.s['overflow-x'] && q.s['overflow-x'] !== 'visible') { port = {x: q.x + q.bd[3] + q.pd[3], y: q.y + q.bd[0] + q.pd[0], w: q.w - hpb(q), h: q.h - vpb(q)}; break; } }
      const q = placed.get(a); if (!q) continue; const fs = b.s['font-size'], m = b.margin ?? b.m, [ox, oy] = q.off ?? [0, 0], in0 = q.x + q.bd[3] + q.pd[3] - ox, up0 = q.y + q.bd[0] + q.pd[0] - oy, in1 = q.sb ? in0 + scrolls.far(q, 0) - q.pd[3] - q.pd[1] + q.sb[0] : q.x + q.w - q.bd[1] - q.pd[1], up1 = q.sb ? up0 + scrolls.far(q, 1) - q.pd[0] - q.pd[2] + q.sb[1] : q.y + q.h - q.bd[2] - q.pd[2], L = len(b.s.left, port.w, fs), R = len(b.s.right, port.w, fs), T = len(b.s.top, port.h, fs), B = len(b.s.bottom, port.h, fs); let dx = 0, dy = 0;
      if (B != null && b.y + b.h > port.y + port.h - B) dy = Math.min(0, Math.max(port.y + port.h - B - b.h, up0 + m[0]) - b.y); if (T != null && b.y + dy < port.y + T) dy += Math.max(0, Math.min(port.y + T, up1 - m[2] - b.h) - b.y - dy);
      if (R != null && b.x + b.w > port.x + port.w - R) dx = Math.min(0, Math.max(port.x + port.w - R - b.w, in0 + m[3]) - b.x); if (L != null && b.x + dx < port.x + L) dx += Math.max(0, Math.min(port.x + L, in1 - m[1] - b.w) - b.x - dx);
      if (dx || dy) { shift(b, dx, dy); stuck.push([b, dx, dy]); }
    }
  }
  // What is in b, scrolled: not what stands in a box outside b.
  let rolling = false; // while it moves
  function roll(b, dx, dy) {
    rolling = true; try {
      for (const r of b.textRuns || []) { r.x += dx; r.y += dy; }
      for (const c of [...b.children, ...b.anons || []]) if ((c.x != null || c.display === 'inline') && c.pos !== 'fixed' && !(c.pos === 'absolute' && !standsIn(c, b))) shift(c, dx, dy, b);
    } finally { rolling = false; }
  }
  const standsIn = (c, b) => !!c.within && (c.within === b || c.within.el !== b.el && b.el.contains(c.within.el));
  function shift(b, dx, dy, top = b) {
    if (b.x != null) { b.x += dx; b.y += dy; } // an inline box has fragments only
    for (const r of b.textRuns || []) { r.x += dx; r.y += dy; }
    for (const l of b.part === 'table' && b.lines || []) { l[0] += dx; l[1] += dy; }
    for (const c of [...b.children || [], ...b.anons || []]) {
      if (c.x == null && c.display !== 'inline' || c.pos === 'fixed') continue;
      const all = c.pos !== 'absolute' || c.within && (c.within === top || top.el?.contains?.(c.within.el)), own = (p, q) => !all && (rolling || [c.s[p], c.s[q]].some(v => v != null && v !== 'auto'));
      const x = own('left', 'right') ? 0 : dx, y = own('top', 'bottom') ? 0 : dy; if (x || y) shift(c, x, y, all ? top : c);
    }
    if (b.frags) for (const r of b.frags.values()) { r.x0 += dx; r.x1 += dx; r.y0 += dy; r.y1 += dy; }
  }

  // The select's option list, drawn by the engine above everything (not part of the page's DOM).
  function popupList() {
    if (!popup) return [];
    const at = boxes.get(popup.select); if (!at) { popup = null; return []; }
    const box = rectOf(popup.select), b = {x: box.x, y: box.y, w: box.width, h: box.height, s: at.s};
    const el = popup.select, opts = el.options, s = b.s;
    const optStyle = o => styles.get(o) || s;
    const lh = Math.max(lineHeightOf(s), 18), w = Math.max(b.w, ...opts.map(o => textSize(o.text || ' ', s)[0] + 16));
    let y = b.y + b.h; const h = lh * opts.length;
    if (y + h > win.innerHeight && b.y - h >= 0) y = b.y - h;
    popup.rect = [b.x, y, w, h]; popup.lh = lh;
    const list = [['f', R2(b.x), R2(y), R2(w), R2(h), 0, rgba(color(optStyle(opts[0] || el)['background-color'], s.color) || [255, 255, 255, 1], 1), null],
      ['b', R2(b.x), R2(y), R2(w), R2(h), [1, 1, 1, 1], SIDES.map(() => [118, 118, 118, 1]), null]];
    const th = textSize('Xg', s)[1];
    opts.forEach((o, i) => {
      const os = optStyle(o), on = i === popup.hover;
      if (on) list.push(['f', R2(b.x + 1), R2(y + i * lh), R2(w - 2), R2(lh), 0, [30, 144, 255, 1], null]);
      list.push(['t', R2(b.x + 6), R2(y + i * lh + (lh - th) / 2), R2(w - 12), R2(th), o.text || ' ', R2(s['font-size']), face(s, o.text), on ? [255, 255, 255, 1] : rgba(os.color || s.color, 1), null]);
    });
    return list;
  }

  // ---------- pointer and controls ----------
  const inside = (r, x, y) => x >= r[0] && y >= r[1] && x < r[0] + r[2] && y < r[1] + r[3];
  function hit(x, y, all) {
    for (let k = hits.length - 1; k >= 0; k--) {
      const {el, r, clip, g, on} = hits[k], [u, v] = back(g.drawn, x, y);
      if (!inside(r, u, v) || on && !on(u, v)) continue;
      let shown = true;
      for (let c = {clip, g}; c && shown; c = c.g.within) shown = (!c.cut || (([a, d]) => c.cut.lists.every(l => l.some(i => onShape(i, a - c.cut.x, d - c.cut.y))))(back(c.g.drawn, x, y))) && (!c.clip || inClip(c.clip, ...back(c.g.drawn, x, y))) && c.g.over.every(q => inClip([...q.slice(0, 4), ...q.slice(10)], ...back(c.g.from ? mul(c.g.from, q.slice(4, 10)) : q.slice(4, 10), x, y)));
      if (shown) { if (!all) return el; all.push(el); }
    }
    return null;
  }
  const chain = el => { const s = new Set(); for (let n = el; n && n.nodeType === 1; n = n.parentNode) s.add(n); return s; };
  const downs = new Map(); // pointer id -> the element it went down on (two fingers press two buttons)
  let drag = null, spot = null; // spot: where the mouse is
  const fire = (el, type) => el.dispatchEvent(d => d.makeEvent(type, {cancelable: type === 'click'}));
  const labelled = l => { const id = l.getAttribute('for'); return id ? document.getElementById(id) : l.querySelector('input,select,button,textarea'); };
  function setRange(el, p) {
    const b = boxes.get(el); if (!b) return;
    const x = back(b.m, p.clientX, p.clientY)[0];
    const th = Math.min(16, Math.max(b.h, 12)), t = Math.max(0, Math.min(1, (x - b.x - th / 2) / Math.max(1, b.w - th)));
    const min = parseFloat(el.min) || 0, max = el.max === '' ? 100 : parseFloat(el.max);
    const before = el.value; el.value = String(min + (max - min) * t);
    if (el.value !== before) fire(el, 'input');
  }
  const point = h => { const [a] = h, [b] = hover; if (a !== b) { dirty = true; hover = h; } };
  // Before routing: the open select list takes the pointer. Returns true when the event is consumed.
  function intercept(type, p) {
    if (!('clientX' in p)) return false; if (!popup) return scrolls.intercept(type, p, pane.stepped ? now : performance.now()); // a replay scrolls the same every time
    const [x, y, w, h] = popup.rect || [0, 0, 0, 0];
    const inside = p.clientX >= x && p.clientX < x + w && p.clientY >= y && p.clientY < y + h;
    const i = inside ? Math.floor((p.clientY - y) / popup.lh) : -1;
    if (type === 'pointermove') { popup.hover = i; return true; }
    if (type === 'pointerdown') { popup.pressed = i; if (!inside) { const sel = popup.select, b = rectOf(sel); popup = null; if (b && p.clientX >= b.left && p.clientY >= b.top && p.clientX < b.right && p.clientY < b.bottom) return true; } return true; }
    if (type === 'pointerup') {
      if (inside && i >= 0) { const sel = popup.select; popup = null; if (sel.selectedIndex !== i) { sel.selectedIndex = i; fire(sel, 'input'); fire(sel, 'change'); } }
      return true;
    }
    return type === 'wheel';
  }
  // After a pointer event went through the DOM: hover, focus, click and the controls' default actions.
  function after(type, target, ev, p) {
    if (type === 'pointermove' || type === 'pointerdown' || type === 'pointerup') { const h = chain(target); if (gameOf(target) && !hits.some(x => x.el === target)) h.clear(); point(h); }
    if (type !== 'pointermove' && type !== 'wheel') dirty = true;
    if (type === 'pointerleave' || type === 'pointercancel') { hover = new Set(); spot = null; scrolls.leave(); }
    if (type === 'pointermove' || type === 'pointerdown') { spot = p.pointerType === 'touch' ? null : [p.clientX, p.clientY]; scrolls.point(target, p); }
    if (type === 'pointerup' || type === 'pointercancel') scrolls.release(p);
    if (type === 'pointercancel') { downs.delete(p.pointerId ?? 1); active = new Set(); if (drag?.id === (p.pointerId ?? 1)) drag = null; }
    if (type === 'pointermove' && edit.dragging()) edit.pull(...back(boxes.get(document.activeElement)?.m, p.clientX, p.clientY));
    const selected = (type === 'pointerup' || type === 'pointercancel') && edit.drop(); // text was selected: no click
    if (type === 'wheel' && !ev.defaultPrevented && !(target.localName === 'textarea' && edit.wheel(target, p.deltaY ?? 0))) scrolls.wheel(target, p, ev);
    if (type === 'pointermove' && drag && drag.id === (p.pointerId ?? 1)) setRange(drag.el, p);
    if (type === 'pointerdown') scrolls.pressedOn(target);
    if (type === 'pointerdown' && (p.button ?? 0) === 0 && p.pointerType !== 'touch' && scrolls.hold(target, p)) { downs.delete(p.pointerId ?? 1); return; } // a bar: no focus, no click
    if (type === 'pointerdown' && (p.button ?? 0) === 0) {
      downs.set(p.pointerId ?? 1, target); active = chain(target);
      edit.setKeyboard(false);
      if (!p.kept) {
        edit.settle();
        // A click moves the focus to the nearest element around that takes it, else to the body (the canvas included).
        let f = target; while (f && f !== document.body && !document._canFocus(f)) f = f.parentElement;
        const inLabel = target.closest?.('label'); if (!(inLabel && document.activeElement === labelled(inLabel))) document._focus(f ?? document.body);
        if (document.activeElement === target && isField(target)) edit.press(target, ...back(boxes.get(target)?.m, p.clientX, p.clientY), p.detail || 1, !!ev.shiftKey);
      }
      if (!ev.defaultPrevented && !target.hasAttribute('disabled')) {
        if (target.localName === 'input' && target.type === 'range') { drag = {el: target, start: target.value, id: p.pointerId ?? 1}; document._capture.set(p.pointerId ?? 1, target); setRange(target, p); }
        if (target.localName === 'select') popup = {select: target, hover: target.selectedIndex};
      }
      if (p.pointerType === 'touch' && drag?.id !== (p.pointerId ?? 1)) scrolls.touch(target, p);
    }
    if (type === 'pointerup' && (p.button ?? 0) === 0) {
      const down = downs.get(p.pointerId ?? 1); downs.delete(p.pointerId ?? 1);
      active = new Set();
      if (drag && drag.id === (p.pointerId ?? 1)) { const d = drag; drag = null; if (d.el.value !== d.start) fire(d.el, 'change'); }
      // A finger keeps its first element until it is lifted; the click needs the finger still there.
      const at = p.pointerType === 'touch' ? hit(p.clientX, p.clientY) : target;
      if (down && at && !gameOf(at) && !selected) {
        let common = at; const a = chain(down); while (common && !a.has(common)) common = common.parentElement;
        if (common && !gameOf(common) && common !== document.documentElement) click(common, p);
      }
    }
  }
  // click, with the checkbox's toggle before the listeners (undone when a listener cancels), then input and change.
  function click(el, p, detail = 1) {
    let own = el; while (own && !['summary', 'a', 'button', 'input', 'select', 'textarea', 'label'].includes(own.localName)) own = own.parentElement;
    let control = el.closest ? el.closest('input,button,select,textarea,label') : null; if (control && control.localName !== 'label' && control.hasAttribute('disabled')) return;
    const isBox = control && control.localName === 'input' && (control.type === 'checkbox' || control.type === 'radio');
    if (isBox && control.hasAttribute('disabled')) return;
    const before = isBox ? control.checked : null;
    if (isBox) control.checked = control.type === 'radio' ? true : !before;
    const ok = el.dispatchEvent(d => d.makeEvent('click', {clientX: p.clientX, clientY: p.clientY, offsetX: p.clientX, offsetY: p.clientY, button: 0, buttons: 0, detail,
      ...(p.pointerType === 'touch' ? {pointerId: p.pointerId, pointerType: 'touch', isPrimary: p.isPrimary} : {})}));
    if (isBox) {
      if (!ok) control.checked = before;
      else if (control.checked !== before) { fire(control, 'input'); fire(control, 'change'); }
      return;
    }
    if (control && control.localName === 'label' && ok) {
      const target = labelled(control);
      if (target && target !== el) { if (document._canFocus(target)) document._focus(target); click(target, p, detail); }
    }
    // A button of a form sends it or resets it.
    // The <summary> that shows opens and closes its <details>.
    if (ok && own?.localName === 'summary' && own.parentElement?.localName === 'details' && own.parentElement._summary === own) { own.parentElement.open = !own.parentElement.open; return; }
    if (ok && own?.localName === 'a' && own.hasAttribute('href')) follow(own.getAttribute('href'));
    if (ok && control && (control.localName === 'button' || control.localName === 'input') && control.form) { if (control.type === 'submit') control.form.requestSubmit(control); else if (control.type === 'reset') control.form.reset(); }
  }

  // A link: to a place in the page it changes location.hash; others are named (a game has no other page here).
  function follow(href) {
    if (/^javascript:/i.test(href)) return; if (href[0] !== '#') { note('JS_UI_LINK_UNSUPPORTED', '<a href="' + href.slice(0, 80) + '"> (not opened)'); return; }
    const to = decodeURIComponent(href.slice(1)), e = to && document.getElementById(to); if (e && document._canFocus(e)) document._focus(e); e?.scrollIntoView();
  }
  document._click = el => { const b = boxes.get(el), [x, y, w, h] = b ? around(partsOf(b)) : [0, 0, 0, 0]; click(el, {clientX: Math.round(x + w / 2), clientY: Math.round(y + h / 2)}, 1); };
  document._pressed = el => active.has(el); document._hover ??= el => hover.has(el);

  // ---------- DOM additions (boxes, checked, computed style) ----------
  // The boxes [x, y, w, h] of an element on the page before its transforms: one for each line it is on when it is inline.
  // The box around the parts; those without a width count only when there is nothing else.
  const partsOf = b => b.x == null && b.frags ? [...b.frags.values()].map(f => [f.x0, f.y0, f.x1 - f.x0, f.y1 - f.y0]) : [[b.x, b.y, b.w, b.h]];
  const around = l => { if (l.some(r => r[2] > 0)) l = l.filter(r => r[2] > 0); const x = Math.min(...l.map(r => r[0])), y = Math.min(...l.map(r => r[1])); return [x, y, Math.max(...l.map(r => r[0] + r[2])) - x, Math.max(...l.map(r => r[1] + r[3])) - y]; };
  const rectFrom = ([x, y, w, h]) => ({left: x, top: y, x, y, width: w, height: h, right: x + w, bottom: y + h});
  const rectsOf = el => { const b = boxes.get(el); return b ? partsOf(b).map(r => b.m ? bounds(b.m, ...r) : r) : null; };
  const rectOf = el => { const l = rectsOf(el); return l && rectFrom(l.length === 1 ? l[0] : around(l)); };
  const baseRect = Element.prototype.getBoundingClientRect;
  Element.prototype.getBoundingClientRect = function () { flush(this); return !gameOf(this) && rectOf(this) || baseRect.call(this); };
  // A canvas whose size the page's CSS gives: [width, height] of its box, null for one that has the size of its picture.
  const Game = win.HTMLCanvasElement?.prototype;
  if (Game) { const own = Game.getBoundingClientRect; Game.getBoundingClientRect = function () { return gameOf(this) ? own.call(this) : Element.prototype.getBoundingClientRect.call(this); }; }
  if (Game) Game._cssSize = function (i) {
    if (!this.isConnected || laying) return null; flush(this, gameOf(this));
    if (!gameOf(this)) { const b = boxes.get(this); return b?.x == null ? 0 : Math.round(i ? b.h - b.bd[0] - b.bd[2] : b.w - b.bd[1] - b.bd[3]); }
    const v = styles?.get(this)?.[i ? 'height' : 'width'], b = v != null && v !== 'auto' ? boxes.get(this) : null;
    return b?.x == null ? null : Math.round(i ? b.h - b.bd[0] - b.bd[2] : b.w - b.bd[1] - b.bd[3]);
  };
  Element.prototype.getClientRects = function () { flush(this); const l = gameOf(this) ? [baseRect.call(this)] : (rectsOf(this) ?? []).map(rectFrom); l.item = i => l[i] ?? null; return l; };
  // The element offsetLeft and offsetTop count from: the nearest positioned one around it, else <body>.
  const parentOf = el => {
    const b = boxes.get(el); if (!b || b.pos === 'fixed' || el === document.body || el === document.documentElement) return null;
    for (let a = el.parentElement; a; a = a.parentElement) { const q = boxes.get(a); if (a === document.body || a === document.documentElement) return document.body; if (q && (q.pos && q.pos !== 'static' || holds(q) || (b.pos ?? 'static') === 'static' && /^(td|th|table)$/.test(a.localName))) return a; } return null;
  };
  const whole = b => around(partsOf(b)), inline = b => b.x == null && !!b.frags;
  const fromParent = (b, i) => { const p = b.el && parentOf(b.el), q = p && p !== document.body && boxes.get(p); let rolled = 0; for (let a = b.el?.parentElement; a && b.pos !== 'fixed'; a = a.parentElement) { const c = boxes.get(a); if (c?.off && (b.pos !== 'absolute' || b.within && standsIn(b, c))) rolled += c.off[i]; if (a === p) break; } return rolled + partsOf(b)[0][i] - (q ? partsOf(q)[0][i] + (inline(q) ? 0 : q.bd[i ? 0 : 3]) : 0); };
  for (const [name, f] of [['offsetWidth', b => whole(b)[2]], ['offsetHeight', b => whole(b)[3]], ['clientWidth', b => inline(b) ? 0 : b.w - b.bd[1] - b.bd[3] - (b.sb?.[0] ?? 0)], ['clientHeight', b => inline(b) ? 0 : b.h - b.bd[0] - b.bd[2] - (b.sb?.[1] ?? 0)], ['offsetLeft', b => fromParent(b, 0)], ['offsetTop', b => fromParent(b, 1)]])
    if (!Object.getOwnPropertyDescriptor(Element.prototype, name)) Object.defineProperty(Element.prototype, name, {get() { flush(this); const b = boxes.get(this); return b ? Math.round(f(b)) : 0; }, configurable: true});
  // The size of what is in a box, which can be more than the box shows.
  const reach = (el, i) => {
    flush(el); const b = boxes.get(el); return !b || b.x == null || gameOf(el) ? 0 : Math.round(b.sb ? scrolls.far(b, i) : extent(b, i));
  };
  function extent(b, i) {
    const x = b.x + b.bd[3], y = b.y + b.bd[0]; let far = b.sb ? 0 : i ? b.h - b.bd[0] - b.bd[2] : b.w - b.bd[1] - b.bd[3]; const end = b.sb ? i ? b.pd[2] - b.sb[1] : b.pd[1] - b.sb[0] : 0, put = (l, t, w, h) => { far = Math.max(far, i ? t + h - y : l + w - x); };
    const walk = q => { const more = q === b || q.anon && b.anons?.includes(q) ? end : 0; for (const r of q.textRuns ?? []) put(r.x, r.y, r.w + (i ? 0 : more), r.h); for (const c of [...q.children ?? [], ...q.anons ?? []]) { if (c.text != null || c.br || c.pos === 'fixed' || c.top || b.sb && c.pos === 'absolute' && !standsIn(c, b)) continue; const last = c.pos === 'absolute' ? 0 : more; if (c.x != null) put(c.x, c.y, c.w + (last && !i ? Math.max(0, last + ((c.margin ?? c.m)?.[1] ?? 0)) : 0), c.h + (last && i ? Math.max(0, last + Math.min(0, (c.margin ?? c.m)?.[2] ?? 0)) : 0) + (i && q === b && inner(b.display) === 'block' && !c.replaced ? Math.max(0, (c.margin ?? c.m)?.[2] ?? 0) : 0)); if (c.x == null || !c.s['overflow-x'] || c.s['overflow-x'] === 'visible') walk(c); } };
    walk(b); if (b.s['overflow-x'] && b.s['overflow-x'] !== 'visible' || i) { const all = b.inside != null && i ? b.inside + b.pd[0] + b.pd[2] - (b.sb?.[1] ?? 0) : 0; far = Math.max(far, all); } return far;
  }
  for (const [name, i] of [['scrollWidth', 0], ['scrollHeight', 1]]) if (!Object.getOwnPropertyDescriptor(Element.prototype, name)) Object.defineProperty(Element.prototype, name, {get() { return reach(this, i); }, configurable: true});
  // Scrolling from the page. The page itself (<html>, <body>) stays where it is.
  const sheet = el => el === document.body || el === document.documentElement, still = () => note('JS_UI_SCROLL_UNSUPPORTED', 'scrolling of the page itself (put it in an element with overflow: auto)');
  function send(el, x, y, more, behavior) {
    if (sheet(el)) { if (x > 0 || y > 0) still(); return; } if (el.localName === 'textarea') { if (y != null) el.scrollTop = (more ? el.scrollTop : 0) + y; return; }
    flush(el); const [a, b] = scrolls.offset(el); scrolls.to(el, x == null ? a : more ? a + x : x, y == null ? b : more ? b + y : y, behavior);
  }
  const finite = v => Number.isFinite(+v) ? +v : 0;
  for (const [name, i] of [['scrollLeft', 0], ['scrollTop', 1]]) if (!Object.getOwnPropertyDescriptor(Element.prototype, name)) Object.defineProperty(Element.prototype, name, {get() { flush(this); return scrolls.offset(this)[i]; }, set(v) { v = finite(v); send(this, i ? null : v, i ? v : null); }, configurable: true});
  for (const [name, more] of [['scrollTo', false], ['scroll', false], ['scrollBy', true]]) Element.prototype[name] = function (x, y) { const o = x !== null && typeof x === 'object', get = v => v === undefined ? null : finite(v); if (arguments.length) send(this, get(o ? x.left : x), get(o ? x.top : y), more, o ? x.behavior : undefined); };
  const show = (el, ways, behavior) => { flush(el); const b = boxes.get(el); if (b && !gameOf(el)) scrolls.reveal(el, around(partsOf(b)), ways, behavior); };
  Element.prototype.scrollIntoView = function (o) { const way = o !== null && typeof o === 'object' ? o : {}; show(this, [way.inline ?? 'nearest', way.block ?? (o === false ? 'end' : 'start')], way.behavior); };
  // The texts on the page, a line each, where they are drawn (language.js looks for those that do not fit).
  document._texts = () => {
    flush(document.body); const out = [];
    for (const b of owners.keys()) for (const r of b.textRuns ?? []) { const [x, y, w, h] = b.m && b.margin ? bounds(b.m, r.x, r.y, r.w, r.h) : [r.x, r.y, r.w, r.h]; if (b.el?.isConnected) out.push({element: b.el, text: r.text, left: x, top: y, right: x + w, bottom: y + h}); }
    return out;
  };
  document._reveal = el => show(el, ['needed', 'needed']);
  Object.defineProperty(Element.prototype, 'offsetParent', {get() { flush(this); return parentOf(this); }, configurable: true});
  if (!Object.getOwnPropertyDescriptor(Input.prototype, 'checked')) Object.defineProperty(Input.prototype, 'checked', {get() { return this._checked ?? this.hasAttribute('checked'); }, set(v) { this._checked = !!v; tree.version++; }, configurable: true});
  for (const C of [Element, Select]) if (!Object.getOwnPropertyDescriptor(C.prototype, 'disabled')) Object.defineProperty(C.prototype, 'disabled', {get() { return this.hasAttribute('disabled'); }, set(v) { v ? this.setAttribute('disabled', '') : this.removeAttribute('disabled'); }, configurable: true});
  // The measures of a shape in its own space.
  const styleOf = el => styles?.get(el) ?? fresh(el) ?? undefined; // of an element in a hidden box too
  const Shape = win.SVGElement?.prototype, laidText = el => { flush(el); const s = styles?.get(el), svg = el.ownerSVGElement, v = svg && viewBox(svg), b = svg && boxes.get(svg); return s && !s.gone ? layText(el, s, v ? {w: v[2], h: v[3]} : {w: b?.w ?? 300, h: b?.h ?? 150}, svgEnv, false) : null; };
  if (Shape) Object.assign(Shape, {
    getBBox() { if (this.localName === 'text') { const [x, y, width, height] = laidText(this)?.box ?? [0, 0, 0, 0]; return {x, y, width, height}; } const c = geometryOf(this, styleOf(this), svgEnv); let r = c && boxOf(c); if (!c) for (const e of this.children) { const q = e._svg && e.getBBox(); if (q && (q.width || q.height)) r = r ? [Math.min(r[0], q.x), Math.min(r[1], q.y), Math.max(r[0] + r[2], q.x + q.width) - Math.min(r[0], q.x), Math.max(r[1] + r[3], q.y + q.height) - Math.min(r[1], q.y)] : [q.x, q.y, q.width, q.height]; } const [x, y, width, height] = r ?? [0, 0, 0, 0]; return {x, y, width, height}; },
    getComputedTextLength() { return laidText(this)?.long ?? 0; }, getNumberOfChars() { return laidText(this)?.where.length ?? 0; },
    getTotalLength() { return lengthOf(geometryOf(this, styleOf(this), svgEnv) ?? []); },
    getPointAtLength(d) { const [x, y] = pointAt(geometryOf(this, styleOf(this), svgEnv) ?? [], d); return {x, y}; },
  });
  // What getComputedStyle gives, as in Chrome: colours as rgb(), sizes, margins and places in px as laid out, the initial value of what nothing sets.
  const START = {display: 'inline', position: 'static', visibility: 'visible', 'overflow-x': 'visible', 'overflow-y': 'visible', 'background-image': 'none', 'background-repeat': 'repeat', 'z-index': 'auto', float: 'none', clear: 'none', 'text-decoration-line': 'none',
    'word-break': 'normal', 'transition-property': 'all', 'transition-duration': '0s', 'transition-delay': '0s', 'transition-timing-function': 'ease', 'animation-name': 'none', 'animation-duration': '0s', 'box-sizing': 'content-box', cursor: 'auto', 'user-select': 'auto', 'pointer-events': 'auto',
    'flex-direction': 'row', 'flex-wrap': 'nowrap', 'justify-content': 'normal', 'align-items': 'normal', 'align-content': 'normal', 'align-self': 'auto', 'justify-items': 'normal', 'justify-self': 'auto', 'grid-template-columns': 'none', 'grid-template-rows': 'none', 'mix-blend-mode': 'normal',
    'object-fit': 'fill', 'object-position': '50% 50%', 'outline-style': 'none', 'outline-offset': '0px', 'vertical-align': 'baseline', order: '0', 'aspect-ratio': 'auto', content: 'normal', 'will-change': 'auto', 'row-gap': 'normal', 'column-gap': 'normal', direction: 'ltr', 'font-style': 'normal',
    'text-align': 'start', 'white-space': 'normal', 'text-transform': 'none', 'line-height': 'normal', isolation: 'auto', 'text-overflow': 'clip', 'touch-action': 'auto', appearance: 'none', resize: 'none'};
  const FOURS = {margin: x => 'margin-' + x, padding: x => 'padding-' + x, 'border-width': x => `border-${x}-width`, 'border-style': x => `border-${x}-style`, 'border-color': x => `border-${x}-color`, inset: x => x};
  const pxOf = v => +(+v).toFixed(4) + 'px', rgbOf = c => c[3] === 1 ? `rgb(${c[0]}, ${c[1]}, ${c[2]})` : `rgba(${c[0]}, ${c[1]}, ${c[2]}, ${+(+c[3]).toFixed(3)})`;
  const shortest = ([a, b, c, d]) => (d !== b ? [a, b, c, d] : c !== a ? [a, b, c] : b !== a ? [a, b] : [a]).join(' ');
  function usedValue(el, s, p, b) {
    if (!s['font-size']) return ''; // not on the page
    const get = q => usedValue(el, s, q, b), fs = s['font-size'], laid = b && b.x != null && !b.svg ? b : null, inside = b && !laid;
    if (FOURS[p]) return shortest(SIDES.map(x => get(FOURS[p](x))));
    switch (p) {
      case 'overflow': { const x = get('overflow-x'), y = get('overflow-y'); return x === y ? x : x + ' ' + y; }
      case 'gap': { const x = get('row-gap'), y = get('column-gap'); return x === y ? x : x + ' ' + y; }
      case 'flex': return ['flex-grow', 'flex-shrink', 'flex-basis'].map(get).join(' ');
      case 'transition': return get('transition-property') === 'all' && get('transition-duration') === '0s' ? 'all' : [get('transition-property'), get('transition-duration'), get('transition-timing-function')].filter(v => v !== 'ease').join(' ');
      case 'border': case 'border-top': case 'border-right': case 'border-bottom': case 'border-left': case 'outline': { const x = p === 'border' ? 'border-top' : p; return ['width', 'style', 'color'].map(k => get(`${x}-${k}`)).join(' '); }
      case 'border-radius': { const c = RADII.map(q => splitValues(get(q))), x = c.map(v => v[0]), y = c.map(v => v[1] ?? v[0]); return x.join() === y.join() ? shortest(x) : shortest(x) + ' / ' + shortest(y); }
      case 'background': return `${get('background-color')} ${get('background-image')} ${get('background-repeat')} scroll ${get('background-position')} / ${get('background-size')} padding-box border-box`;
    }
    const v = s[p], side = SIDES.findIndex(x => p.endsWith(x) || p.startsWith(`border-${x}-`)), length = x => { const n = typeof x === 'number' ? x : len(x, NaN, fs); return n == null || Number.isNaN(n) ? String(x) : pxOf(n); };
    if (/(^|-)color$/.test(p) || p === 'fill' || p === 'stroke') { const c = Array.isArray(v) ? v : v === 'none' || (p === 'fill' || p === 'stroke') && v == null && p === 'stroke' ? null : color(v == null ? p === 'background-color' ? 'transparent' : p === 'fill' || p === 'stop-color' ? 'black' : 'currentcolor' : v, s.color); return c ? rgbOf(c) : v ?? 'none'; }
    if (p === 'width' || p === 'height') { const w = p === 'width'; if (inside && !b.svg) return 'auto'; if (laid) { const n = w ? b.w : b.h, off = s['box-sizing'] === 'border-box' ? 0 : w ? b.bd[1] + b.bd[3] + b.pd[1] + b.pd[3] : b.bd[0] + b.bd[2] + b.pd[0] + b.pd[2]; return pxOf(Math.max(0, n - off)); } }
    if (/^border-\w+-width$/.test(p)) return !v && !b?.bd || !/^(?!none|hidden)./.test(s[p.replace('width', 'style')] ?? 'none') ? '0px' : laid ? pxOf(b.bd[side]) : length(v ?? '3px');
    if (/^border-\w+-style$/.test(p)) return v ?? 'none';
    if (p === 'outline-width') return length(v ?? '3px');
    if (/^padding-(top|right|bottom|left)$/.test(p)) return laid ? pxOf(b.pd[side]) : length(v ?? '0px');
    if (/^margin-(top|right|bottom|left)$/.test(p)) { const m = b?.margin ?? b?.m; if (laid && b.mAuto?.[side] && el.parentElement && (b.pos ?? 'static') === 'static') { const q = boxes.get(el.parentElement); if (q?.x != null && (side === 1 || side === 3)) return pxOf(Math.max(0, side === 3 ? b.x - q.x - q.bd[3] - q.pd[3] : q.x + q.w - q.bd[1] - q.pd[1] - b.x - b.w)); return '0px'; } return laid && m ? pxOf(m[side]) : length(v ?? '0px'); }
    if (SIDES.includes(p)) {
      const pos = s.position ?? 'static'; if (!laid || pos === 'static') return v == null ? 'auto' : length(v);
      if (pos !== 'absolute' && pos !== 'fixed') { const o = s[{left: 'right', right: 'left', top: 'bottom', bottom: 'top'}[p]], n = v == null || v === 'auto' ? null : len(v, NaN, fs); if (n != null && !Number.isNaN(n)) return pxOf(n); const k = o == null || o === 'auto' ? 0 : len(o, NaN, fs); return pos !== 'relative' || Number.isNaN(k) || k == null ? v ?? 'auto' : pxOf(-k); }
      const h = parentOf(el), whole = !h || h === document.body && (boxes.get(h)?.s.position ?? 'static') === 'static', m = b.margin ?? b.m, at = {left: el.offsetLeft - m[3], top: el.offsetTop - m[0]};
      if (p === 'left' || p === 'top') return pxOf(at[p]); return pxOf(p === 'right' ? (whole ? win.innerWidth : h.clientWidth) - at.left - b.w - m[1] - m[3] : (whole ? win.innerHeight : h.clientHeight) - at.top - b.h - m[0] - m[2]);
    }
    if (p === 'display' && v && !/^(none|contents)$/.test(v)) { const q = boxes.get(el.parentElement)?.s.display ?? ''; if (/flex|grid/.test(q) || /^(absolute|fixed)$/.test(s.position) || s.float && s.float !== 'none') return v === 'inline' || v === 'inline-block' ? 'block' : v.replace(/^inline-/, ''); return v; }
    if (p === 'transform') return !v || v === 'none' ? 'none' : `matrix(${matrixOf(v, b?.w ?? 0, b?.h ?? 0, fs).map(num).join(', ')})`;
    if (p === 'transform-origin') { let [x = '50%', y = '50%'] = splitValues(v ?? ''); if (/^(top|bottom)$/.test(x) || /^(left|right)$/.test(y)) [x, y] = [y, x]; const w = laid?.w ?? 0, h = laid?.h ?? 0, at = {left: '0%', top: '0%', center: '50%', right: '100%', bottom: '100%'}; return laid || inside ? `${pxOf(len(at[x] ?? x, w, fs) ?? 0)} ${pxOf(len(at[y] ?? y, h, fs) ?? 0)}` : `${at[x] ?? x} ${at[y] ?? y}`; }
    if (p === 'line-height') return v == null || v === 'normal' ? 'normal' : pxOf(typeof v === 'string' && !/^[\d.]+$/.test(v) ? lineHeightOf(s) : v * fs);
    if (p === 'font-size') return +(+v).toFixed(4) + 'px'; if (p === 'letter-spacing' && typeof v === 'number') return v + 'px';
    if (p === 'min-width' || p === 'min-height') return v == null || v === 'auto' ? /flex|grid/.test(boxes.get(el.parentElement)?.s.display ?? '') ? 'auto' : '0px' : length(v);
    if (v == null) return START[p] ?? INITIAL[p] ?? '';
    return LENGTHS.includes(p) ? length(v) : String(v).replace(/(^|[\s,(-])\.(?=\d)/g, '$10.');
  }
  win.getComputedStyle = (el, pseudo) => {
    flush(el);
    const kind = pseudo && /^::?(before|after)$/i.exec(pseudo)?.[1].toLowerCase(), s = (styles && styles.get(kind ? pseudos.get(el)?.[kind] : el)) || {};
    const get = p => {
      if (p.startsWith('--')) { const v = s.vars?.[p]; return v == null ? '' : v.includes('var(') ? substitute(v, s.vars) ?? '' : v; }
      return usedValue(el, s, p, kind ? null : boxes.get(el));
    };
    return new Proxy({getPropertyValue: get}, {get: (t, k) => k in t ? t[k] : typeof k === 'string' ? get(kebab(k)) : undefined});
  };

  // What cuts an element: the boxes around it whose overflow is not visible, up to root.
  const cutsOf = (el, root) => {
    const out = []; for (let a = el.parentElement; a && a !== root && a !== document.body && a !== document.documentElement; a = a.parentElement) { const s = styles.get(a); if (s && [s['overflow-x'], s['overflow-y']].some(v => v && v !== 'visible') && boxes.get(a)?.x != null) out.push(insideRect(a)); }
    return out;
  };
  const insideRect = el => { const b = boxes.get(el), s = styles.get(el); if (b?.x == null) return null; const cut = [s['overflow-x'], s['overflow-y']].some(v => v && v !== 'visible'); const r = cut ? [b.x + b.bd[3], b.y + b.bd[0], b.w - b.bd[1] - b.bd[3], b.h - b.bd[0] - b.bd[2]].map((v, i) => i > 1 ? v - (b.sb?.[i - 2] ?? 0) : v) : [b.x, b.y, b.w, b.h]; return rectFrom(b.m ? bounds(b.m, ...r) : r); };
  const pane = {
    // For ResizeObserver and IntersectionObserver (observers.js), after the frame's animation callbacks.
    layout(time) { now = time; layout(); }, clips: cutsOf, inside: insideRect, rect: el => !el.isConnected || !boxes.has(el) ? null : el.localName === 'canvas' ? el.getBoundingClientRect() : rectOf(el),
    box(el) {
      const b = el.isConnected && boxes.get(el); if (!b) return null; if (el.localName === 'canvas') { const w = el.clientWidth, h = el.clientHeight; return {x: 0, y: 0, width: w, height: h, outerWidth: w, outerHeight: h, left: 0, top: 0}; }
      if (el._svg && el.localName !== 'svg') { const q = el.getBBox(); return {x: q.x, y: q.y, width: q.width, height: q.height, outerWidth: q.width, outerHeight: q.height, left: 0, top: 0}; }
      if (b.x == null) return null; // inline: no size of its own
      const [t, r, d, l] = SIDES.map((_, k) => b.bd[k] + b.pd[k]); return {x: b.x + l, y: b.y + t, width: Math.max(0, b.w - l - r), height: Math.max(0, b.h - t - d), outerWidth: b.w, outerHeight: b.h, left: b.pd[3], top: b.pd[0]};
    },
    intercept, after,
    hit(x, y) { return hit(x, y); },
    // For elementsFromPoint: with what a script just changed, from the top, each once; at the end what the hits leave out.
    under(x, y) {
      if (!laying && (laid[2] !== tree.version || rolled || !styles)) hits = layout().hits; const l = []; hit(x, y, l); const all = document.body.getElementsByTagName('canvas').filter(gameOf), game = all.at(-1); if (game && !document._isInert(game) && !l.includes(game) && styles.get(game) && !styles.get(game).gone && styles.get(game)['pointer-events'] !== 'none') l.push(game);
      return [...new Set([...l, document.body, document.documentElement])].filter(e => e === document.documentElement || !document._top.length || document._top.at(-1).contains(e));
    },
    // Where offsetX and offsetY count from: the padding box; null for the game's canvas and the page itself.
    corner(el) { const b = gameOf(el) || el === document.body || el === document.documentElement ? null : boxes.get(el); return b?.x == null ? null : p => { const [x, y] = back(b.m, p.clientX, p.clientY); return [x - b.x - b.bd[3], y - b.y - b.bd[0]]; }; },
    hovered: el => hover.has(el),
    key(ev, prevented) { dirty = true; edit.key(ev, prevented); if (ev.type === 'keydown' && !prevented) scrolls.key(ev); },
    // Before the frame's animation callbacks: boxes that glide move on, scroll and scrollend events.
    scrolls: t => scrolls.step(t), text(t) { dirty = true; return edit.text(t); }, composition(m) { dirty = true; return edit.compose(m); }, composing: () => edit.composing(), windowFocus(on) { dirty = true; return edit.setWindow(on); },
    // After the frame's animation callbacks: the display list as JSON when it changed, else null.
    // time: the frame's requestAnimationFrame time in ms, the clock of the transitions.
    frame(force, time = now) {
      now = time; askedFrame(); scripted.step(); edit.tick(now);
      const {list, hits: h} = layout(); hits = h; focusFrame();
      if (scrolls.moved() && spot && !scrolls.busy()) { const t = hit(...spot); point(t ? chain(t) : new Set()); }
      edit.frame((el, x, y) => { const m = boxes.get(el)?.m; return m ? on(m, x, y) : [x, y]; });
      if (!worked && !force && !popup && !listed && !ended.length && !scripted.news.length) return null; // the same picture
      if (worked) turn++; worked = false; listed = !!popup;
      const all = list.concat(popupList());
      if (images.size) dropImages(); if (drawings.size || cutouts.size) dropDrawings(); if (arts.size) dropArts();
      // After the frame's styles, so what a listener changes shows in the next frame.
      for (const [el, type, propertyName, elapsedTime] of ended.splice(0)) (el.host ?? el).dispatchEvent(d => d.makeEvent(type, {[type.startsWith('animation') ? 'animationName' : 'propertyName']: propertyName, elapsedTime, pseudoElement: el.pseudo ? '::' + el.pseudo : '', cancelable: false}));
      for (const [a, type, currentTime] of scripted.news.splice(0)) {
        const e = document.makeEvent(type, {currentTime, timelineTime: now, bubbles: false, cancelable: false}); a.dispatchEvent(e);
        try { a['on' + type]?.call(a, e); } catch (x) { if (!globalThis.__pageError) throw x; globalThis.__pageError(x); }
      }
      const json = JSON.stringify(all);
      if (json === last && !force) return null;
      last = json; return json;
    },
    camel,
  };
  return pane;
}
