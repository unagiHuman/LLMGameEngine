import {displayUrl} from './network.js';
// The style sheets of a page in the order of the document: <style> and <link rel="stylesheet"> (files beside the page), with their
// @import. The visible UI (Engine.Js.Game ui.js) and the page's fonts (fonts.js) read them here.
const texts = new Map(); // url -> the text with its @import and url() worked out, null: it could not be read
const seen = new WeakMap(); // <link> -> the url it told 'load' or 'error' for
let list = [], stamp = '', owner = null;
function read(url) {
  if (url.protocol === 'data:') { const m = /^data:([^,]*?)(;base64)?,(.*)$/is.exec(url.href); return m ? m[2] ? new TextDecoder().decode(Uint8Array.from(atob(decodeURIComponent(m[3])), c => c.charCodeAt(0))) : decodeURIComponent(m[3]) : null; }
  if (url.protocol !== 'file:') return null;
  try { const u = new URL(url.href); u.search = u.hash = ''; return process.getBuiltinModule('node:fs').readFileSync(process.getBuiltinModule('node:url').fileURLToPath(u.href), 'utf8'); } catch { return null; }
}
const PARTS = /("(?:\\.|[^"\\\n])*"|'(?:\\.|[^'\\\n])*')|\/\*[\s\S]*?\*\//g, IMPORT = /@import\s+(?:url\(\s*(?:"([^"]*)"|'([^']*)'|([^)\s"']*))\s*\)|"([^"]*)"|'([^']*)')\s*([^;]*);/gi;
function load(href, base, doc, above = []) {
  let url; try { url = new URL(href, base); } catch { return null; }
  if (texts.has(url.href)) return texts.get(url.href); if (above.includes(url.href)) return '';
  let t = read(url); if (t == null) { doc._notes?.add('JS_UI_CSS_LOAD_FAILED: ' + displayUrl(href) + (/^https?:/.test(url.protocol) ? ' (only files beside the page are read)' : ' (no such file)')); texts.set(url.href, null); return null; }
  t = t.replace(/^\ufeff/, '').replace(PARTS, (m, string) => string ?? '');
  // A url() counts from the sheet, not from the page.
  t = t.replace(/(@import\s+)?url\(\s*(?:"([^"]*)"|'([^']*)'|([^)\s"']*))\s*\)/gi, (m, at, a, b, c) => { const v = a ?? b ?? c ?? ''; if (at || !v || /^(data:|#)/i.test(v)) return m; try { return `url("${new URL(v, url).href}")`; } catch { return m; } });
  t = imports(t, url, doc, [...above, url.href]); texts.set(url.href, t); return t;
}
const imports = (t, base, doc, above) => !/@import/i.test(t) ? t : t.replace(IMPORT, (m, a, b, c, d, e, media) => {
  const inside = load(a ?? b ?? c ?? d ?? e, base, doc, above) ?? ''; media = media.trim().replace(/^layer(\([^)]*\))?\s*/i, ''); return media ? `@media ${media} {\n${inside}\n}` : inside;
});
// [{el, text, media}]; the same array while nothing changed.
export function pageSheets(doc) {
  const out = []; let key = '';
  for (const el of doc.documentElement._walk()) {
    const tag = el.localName; let text;
    if (tag === 'style') { text = el.textContent; if (/@import/i.test(text)) text = imports(text.replace(PARTS, (m, string) => string ?? ''), doc._baseUrl, doc, []); }
    else if (tag === 'link' && /(^|\s)stylesheet(\s|$)/i.test(el.getAttribute('rel') ?? '') && !/(^|\s)alternate(\s|$)/i.test(el.getAttribute('rel')) && el.hasAttribute('href') && !el.hasAttribute('disabled')) {
      const href = el.getAttribute('href'); text = load(href, doc._baseUrl, doc);
      if (seen.get(el) !== href) { seen.set(el, href); const type = text == null ? 'error' : 'load'; setTimeout(() => el.dispatchEvent(d => d.makeEvent(type, {bubbles: false, cancelable: false})), 0); }
    }
    if (!text) continue; const media = el.getAttribute('media') ?? ''; out.push({el, text, media}); key += media + '\u0001' + text + '\u0000';
  }
  if (key !== stamp || doc !== owner) { stamp = key; owner = doc; list = out; } return list;
}
