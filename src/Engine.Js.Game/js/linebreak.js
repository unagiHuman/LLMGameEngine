// Engine.Js.Game: where a line of text can break. ROWS[a][b] is 1 where Chrome 159 breaks between a character of class a and one of
// class b, read from its layout of every pair (white-space: normal, line-break: auto); CLASSES has the characters of a class as
// hexadecimal ranges. Characters that are in none are ideographs (IDEOGRAPHS) or letters. Thai and the like break between the words
// of Intl.Segmenter's dictionary, as in Chrome.
// ThreeLineBreak.cs (Engine.Three) has the same table.
const CLASSES = [
  '21 7d',
  '22',
  '23 26 2a 3d-3e 7e',
  '24',
  '25',
  '27',
  '28 5b 7b',
  '29 2c 2e 3a-3b 5d',
  '2b 5c',
  '2d',
  '2f',
  '30-39',
  '3c',
  '3f',
  '40-5a 5e-7a',
  '7c',
  'a0 2011',
  'a1 bf 201a 201e 2045',
  'a2 b0 2030-2037 2057 2103 ff05 ffe0',
  'a3-a5 b1 20ac 2116 ff04 ffe1 ffe5-ffe6',
  'ffe8-ffee', // letters, symbols
  'ab bb 2018-2019 201b-201d 201f 2039-203a',
  'ad',
  'b4',
  '200b',
  '2010 2012-2013',
  '2014',
  '2024-2026 203c-203d 2047-2049 3005 301c 303b-303c 309b-309e 30a0 30fb 30fd-30fe ff1a-ff1b ff65 ff9e-ff9f',
  '2027 2056 2058-205b 205d-205e',
  '2044',
  '2046 3001-3002 3009 300b 300d 300f 3011 3015 3017 3019 301b 301e-301f ff01 ff09 ff0c ff0e ff1f ff3d ff5d ff60-ff61 ff63-ff64',
  '2060',
  '2600-2603 2614-2615 2618 261a-261f 2639-263b 2668 2764', // ideographs, kana
  '3008 300a 300c 300e 3010 3014 3016 3018 301a 301d ff08 ff3b ff5b ff5f ff62',
  '302e-302f 3035',
  '1f1ef',
  'fffc',
];
const ROWS = [
  '0000001000001000011110010010000011011',
  '0000001000001000000000000000000000000',
  '0000001000001000000000010010000011011',
  '0000000000000000011100010010000001011',
  '0000001000001000011100010010000011011',
  '0000000000000000000000000000000000000',
  '0000000000000000000000000000000000000',
  '0000001000001000011100010010000011011',
  '0000001000001000011100010010000001011',
  '0110111011001011111100010010000011011',
  '0000000000000000011110010010000011011',
  '0000000000000000000000010010000011011',
  '0000000000000000000000010010000011011',
  '0011101011011011011110010010000011011',
  '0000000000000000000000010010000011011',
  '0000001000001000111110010010000011011',
  '0000000000000000000000000000000000000',
  '0000000000000000000000000000000000000',
  '0001101010000000011100010010000011011',
  '0001101010000000011100010010000001011',
  '0000000000000000000000010010000011011',
  '0000000000000000000000000000000000000',
  '0011101010011010111110010010000011011',
  '0000000000000000000000000000000000001',
  '1111111111111111111111010111111011111',
  '0001101010010000111100010010000011011',
  '0011101010011010011110010000000011011',
  '0011101010011010011110010010000011011',
  '0011101010011010111110010010000011011',
  '0001101010000000011100010010000011011',
  '0011101010011010011110010010000011011',
  '0000000000000000000000000000000000000',
  '0011001010011010010110010010000011011',
  '0000000000000000000000000000000000000',
  '0000000000000000000000010010000011011',
  '0011101010011010011110010010000011001',
  '0011101011011011011110110111100011011',
];
const IDEOGRAPH = 32, LETTER = 20, LATIN = 14, DIGIT = 11, IDEOGRAPHS = [[0x2e80, 0xa4cf], [0xac00, 0xd7af], [0xf900, 0xfaff], [0xfe30, 0xfe4f], [0xff00, 0xffef], [0x1f000, 0x1faff], [0x20000, 0x3ffff]];
const table = new Map(); CLASSES.forEach((l, k) => { for (const r of l.split(' ')) if (r) { const [a, b = a] = r.split('-').map(v => parseInt(v, 16)); for (let c = a; c <= b; c++) table.set(c, k); } });
const known = new Map(); // code point -> class, -1: belongs to the character before it
function classOf(c) {
  let k = table.get(c) ?? known.get(c); if (k !== undefined) return k;
  k = c === 0x200d || c >= 0x1f3fb && c <= 0x1f3ff || c >= 0x300 && /\p{M}/u.test(String.fromCodePoint(c)) ? -1 : IDEOGRAPHS.some(r => c >= r[0] && c <= r[1]) ? IDEOGRAPH : LETTER;
  known.set(c, k); return k;
}
const word = k => k === LETTER || k === LATIN || k === DIGIT;
// Whether a line can break between the code points a and b (b after a; before: the character a mark at a belongs to), with the word-break of the text.
// earlier: what is before a. After a hyphen that joins to a letter or a digit a line can break before a digit too (10-20).
const plain = c => c >= 48 && c <= 57 || c >= 65 && c <= 90 || c >= 97 && c <= 122;
export function breaks(a, b, how, before = a, earlier = 0) {
  if (a === 0x200d) return false; if (a === 45 && b >= 48 && b <= 57) return plain(earlier);
  let q = classOf(b), p = classOf(a); if (q < 0) return false; if (p < 0) p = Math.max(0, classOf(before));
  if (how === 'break-all') { if (word(p)) p = IDEOGRAPH; if (word(q)) q = IDEOGRAPH; }
  else if (how === 'keep-all' && (p === IDEOGRAPH || word(p)) && (q === IDEOGRAPH || word(q))) return false;
  return ROWS[p][q] === '1';
}
export const OBJECT = 0xfffc; // an inline box, in breaks()
export const lastOf = t => { const c = t.charCodeAt(t.length - 1); return c >= 0xdc00 && c < 0xe000 && t.length > 1 ? t.codePointAt(t.length - 2) : c; };
// Thai, Lao, Burmese and Khmer: the places between two words, from a dictionary.
const DICTIONARY = /[\u0e01-\u0eff\u1000-\u109f\u1780-\u17ff\uaa60-\uaa7f]/, segmenter = typeof Intl === 'object' && Intl.Segmenter ? new Intl.Segmenter('th', {granularity: 'word'}) : null, cutUp = new Map();
function wordsOf(t) {
  let l = cutUp.get(t); if (l) return l; l = [];
  for (const {segment: q} of segmenter.segment(t)) if (l.length && DICTIONARY.test(q[0]) && DICTIONARY.test(l.at(-1).at(-1))) l.push(q); else if (l.length) l[l.length - 1] += q; else l.push(q);
  if (cutUp.size > 2000) cutUp.clear(); cutUp.set(t, l); return l;
}
// The parts of t between which a line can break: runs of spaces (with tabs: as in a field), and text without a place to break.
export function pieces(t, how, tabs) {
  const out = []; let from = 0, last = -1, base = -1, earlier = -1, space = false;
  for (let k = 0; k < t.length;) {
    const c = t.codePointAt(k), blank = c === 32 || tabs && c === 9;
    if (k && (blank !== space || !blank && breaks(last, c, how, base, earlier))) { out.push(t.slice(from, k)); from = k; }
    space = blank; earlier = last; last = c; if (classOf(c) >= 0) base = c; k += c > 0xffff ? 2 : 1;
  }
  if (from < t.length) out.push(t.slice(from)); return how !== 'break-all' && segmenter && DICTIONARY.test(t) ? out.flatMap(p => DICTIONARY.test(p) ? wordsOf(p) : [p]) : out;
}
