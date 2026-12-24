// The XML half of DOMParser: well-formed XML with namespaces, CDATA and the entities a document declares itself. make: {element(name,
// attributes, namespace) -> node, text(data) -> node, cdata(data) -> node}. Gives {root, error}: the tree up to the first error, as Chrome keeps it. Comments
// and processing instructions are not kept.
export const XML_NS = 'http://www.w3.org/XML/1998/namespace', XLINK_NS = 'http://www.w3.org/1999/xlink', XMLNS_NS = 'http://www.w3.org/2000/xmlns/';
class Malformed extends Error { }

export function parseXml(source, make) {
  const s = String(source).replace(/^\ufeff/, '').replace(/\r\n?/g, '\n'), entities = new Map([['amp', '&'], ['lt', '<'], ['gt', '>'], ['quot', '"'], ['apos', "'"]]);
  let i = 0, root = null;
  const stack = []; // {node, name, scope, line}
  const lineOf = at => { let n = 1; for (let k = s.indexOf('\n'); k >= 0 && k < at; k = s.indexOf('\n', k + 1)) n++; return n; };
  const fail = (what, at = i) => { throw new Malformed(`error on line ${lineOf(at)} at column ${at - s.lastIndexOf('\n', at - 1)}: ${what}`); };
  const past = (mark, what, from = i) => { const e = s.indexOf(mark, from); if (e < 0) fail(what + ' not terminated', s.length); return e; };
  const decode = (t, at, depth = 0) => !t.includes('&') ? t : t.replace(/&([^;&\s<]*)(;?)/g, (m, name, end, k) => {
    if (!end) fail(name ? "EntityRef: expecting ';'" : 'xmlParseEntityRef: no name', at + k);
    const c = /^#(?:x([0-9a-f]+)|(\d+))$/i.exec(name);
    if (c) { const v = c[1] ? parseInt(c[1], 16) : +c[2]; if (!v || v > 0x10ffff) fail(`xmlParseCharRef: invalid xmlChar value ${v}`, at + k); return String.fromCodePoint(v); }
    if (!entities.has(name) || depth > 8) fail(`Entity '${name}' not defined`, at + k + m.length);
    const v = entities.get(name); return v.length > 1 ? decode(v, at + k, depth + 1) : v;
  });
  const NAME = /[^\s\/>=<"'&]+/y, ATTRIBUTE = /(\s*)([^\s\/>=<"'&]+)\s*=\s*(?:"([^"<]*)"|'([^'<]*)')/y, SPACE = /\s*/y;
  const at = (re, from) => { re.lastIndex = from; return re.exec(s); };
  const split = name => { const c = name.indexOf(':'); return c > 0 ? [name.slice(0, c), name.slice(c + 1)] : ['', name]; };
  function open() {
    const start = i, name = at(NAME, i + 1)?.[0]; if (!name || /^[\d.-]/.test(name)) fail('StartTag: invalid element name', i + 1);
    i += 1 + name.length; const attributes = [], had = new Set(); let scope = stack.at(-1)?.scope ?? {'': null, xml: XML_NS};
    for (let m; (m = at(ATTRIBUTE, i));) {
      if (!m[1]) fail('attributes construct error'); if (had.has(m[2])) fail(`Attribute ${m[2]} redefined`);
      const raw = m[3] ?? m[4], v = decode(raw.replace(/[\t\n]/g, ' '), i + m[0].length - raw.length - 1); had.add(m[2]); attributes.push([m[2], v]); i += m[0].length;
      if (m[2] === 'xmlns') scope = {...scope, '': v || null}; else if (m[2].startsWith('xmlns:')) scope = {...scope, [m[2].slice(6)]: v};
    }
    i += at(SPACE, i)[0].length; const closed = s.startsWith('/>', i);
    if (!closed && s[i] !== '>') { if (i >= s.length) fail(`Couldn't find end of Start Tag ${name}`); const a = at(NAME, i)?.[0]; fail(a ? s[i + a.length] === '=' ? 'AttValue: " or \' expected' : `Specification mandates value for attribute ${a}` : 'attributes construct error'); }
    const checkPrefixes = () => { for (const [n] of [[name], ...attributes]) { const [p] = split(n); if (p && p !== 'xmlns' && !(p in scope)) fail(`Namespace prefix ${p}${n === name ? '' : ' for ' + split(n)[1]} on ${split(name)[1]} is not defined`); } };
    if (root && !stack.length) { i = start; fail('Extra content at the end of the document'); }
    const node = make.element(name, attributes, scope[split(name)[0]] ?? null); // stays in the tree also with a prefix that stands for nothing
    if (stack.length) stack.at(-1).node.appendChild(node); else root = node;
    checkPrefixes(); i += closed ? 2 : 1;
    if (!closed) stack.push({node, name, scope, line: start});
  }
  // <!DOCTYPE ...>: only the entities it gives a text are of use.
  function doctype() {
    const start = i; let quote = '', inside = false;
    for (; i < s.length; i++) {
      const c = s[i];
      if (quote) { if (c === quote) quote = ''; } else if (c === '"' || c === "'") quote = c; else if (inside && s.startsWith('<!--', i)) i = past('-->', 'Comment') + 2;
      else if (c === '[') inside = true; else if (c === ']') inside = false; else if (c === '>' && !inside) break;
    }
    if (i >= s.length) fail('DOCTYPE improperly terminated'); i++;
    for (const m of s.slice(start, i).matchAll(/<!ENTITY\s+([^\s%]+)\s+(?:"([^"]*)"|'([^']*)')\s*>/g)) if (!entities.has(m[1])) entities.set(m[1], m[2] ?? m[3]);
  }
  try {
    let text = ''; const flush = () => { if (text) { stack.at(-1).node.appendChild(make.text(text)); text = ''; } };
    if (!s) fail('Document is empty');
    while (i < s.length) {
      if (s[i] !== '<') {
        const e = s.indexOf('<', i), end = e < 0 ? s.length : e, part = s.slice(i, end);
        if (stack.length) { text += decode(part, i); if (e < 0) { i = end; break; } } else if (part.trim()) { i += part.search(/\S/); fail(root ? 'Extra content at the end of the document' : "Start tag expected, '<' not found"); }
        i = end;
      } else if (s.startsWith('<!--', i)) i = past('-->', 'Comment', i + 4) + 3;
      else if (s.startsWith('<![CDATA[', i) && stack.length) { const e = past(']]>', 'CData section'); flush(); stack.at(-1).node.appendChild(make.cdata(s.slice(i + 9, e))); i = e + 3; }
      else if (s.startsWith('<?', i)) { if (/^<\?xml\s/i.test(s.slice(i, i + 6)) && i) fail('XML or text declaration not at start of entity'); i = past('?>', 'PI') + 2; }
      else if (s.startsWith('<!DOCTYPE', i) && !root) doctype();
      else if (s[i + 1] === '/') {
        flush(); const top = stack.pop(), name = at(NAME, i + 2)?.[0] ?? '', e = i + 2 + name.length; if (!top) fail('Extra content at the end of the document');
        const end = e + at(SPACE, e)[0].length; if (name !== top.name) { i = end + 1; fail(`Opening and ending tag mismatch: ${top.name} line ${lineOf(top.line)} and ${name}`); } if (s[end] !== '>') fail("expected '>'", end); i = end + 1;
      } else { flush(); open(); }
    }
    flush();
    if (stack.length) fail(`Premature end of data in tag ${stack.at(-1).name} line ${lineOf(stack.at(-1).line)}`); if (!root) fail('Document is empty');
  } catch (e) { if (!(e instanceof Malformed)) throw e; return {root, error: e.message}; }
  return {root, error: null};
}
