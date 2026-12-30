// Diagnostic fixture ONLY. The shipping runtime never enables V8's native syntax.
// Emit ASCII so that logcat and Windows console code pages don't affect comparison.
const at = new Date('2026-01-02T03:04:05Z');
const locales = ['ja-JP', 'en-US', 'ar-EG', 'de-DE', 'hi-IN', 'fr-FR', 'th-TH', 'zh-TW'];
const text = 'か\u3099 e\u0301 ㍿ １２ 🐟';
const numbers = locales.map(l => (1234567.5).toLocaleString(l, {minimumFractionDigits: 2}));
const calendar = new Intl.DateTimeFormat('ja-JP-u-ca-japanese',
  {timeZone: 'Asia/Tokyo', era: 'short', year: 'numeric', month: 'long', day: 'numeric'}).format(at);
const result = {
  node: process.versions.node, v8: process.versions.v8, icu: process.versions.icu,
  locales: Intl.NumberFormat.supportedLocalesOf(locales),
  numbers, calendar,
  sort: ['ä', 'a', 'ö', 'z'].sort(new Intl.Collator('sv').compare),
  props: [/^\p{Script=Han}+$/u.test('東京'), /^\p{Emoji}$/u.test('🐟'), /^\p{Letter}+$/u.test('123')],
  normalized: ['NFC','NFD','NFKC','NFKD'].map(form => text.normalize(form)),
  utf8: new TextDecoder().decode(new TextEncoder().encode(text)),
  sjis: new TextDecoder('shift_jis').decode(Uint8Array.of(0x93,0xfa,0x96,0x7b)),
  latin: new TextDecoder('windows-1252').decode(Uint8Array.of(0x80,0xe9))
};
if (result.locales.length !== locales.length || result.sjis !== '日本' || result.utf8 !== text ||
    !result.normalized[0].startsWith('が é') || result.props.join() !== 'true,true,false') throw Error('ICU self-test failed');
function hot(x) { return (3 * x + 1) | 0; }
%PrepareFunctionForOptimization(hot);
hot(1); hot(2);
%OptimizeFunctionOnNextCall(hot);
if (hot(14) !== 43) throw Error('JIT output');
const status = %GetOptimizationStatus(hot);
// Pinned V8 src/runtime/runtime.h OptimizationStatus bits 3 and 5.
result.optimized = !!(status & 8);
result.turboFan = !!(status & 32);
if (!result.optimized) throw Error('JIT disabled');
globalThis.__toolOutput = JSON.stringify(result).replace(/[^\x20-\x7e]/g, c =>
  '\\u' + c.charCodeAt(0).toString(16).padStart(4,'0'));
