// node eng/verify-js-language.mjs [name part]   (Node 22 or later; no GPU, no .NET, no browser; about 1 s)
// js/engine/language.js: the language found, texts with places, numbers and plurals, changed while running, what is wrong in the tables; and words of languages without spaces.
import assert from 'node:assert/strict'; import {Language, nearest} from '../src/Engine.Js.Game/js/language.js'; import {pieces} from '../src/Engine.Js.Game/js/linebreak.js';
const said = []; console.warn = t => said.push(t); const only = process.argv[2] ?? '';
const box = (m = new Map()) => ({getItem: k => m.get(k) ?? null, setItem: (k, v) => m.set(k, String(v)), m}), player = (...l) => Object.defineProperty(globalThis, 'navigator', {value: {languages: l, language: l[0]}, configurable: true});
const T = {en: {start: 'Start', menu: {end: 'Quit', list: ['a', 'b']}, found: {one: '{n} shell', other: '{n} shells'}, both: '{a} and {b}', by: n => 'x'.repeat(n), only: 'here'},
  ja: {start: 'はじめる', menu: {end: 'やめる', list: ['あ']}, found: '貝 {n} 個', both: '{b}と{a}', by: n => 'あ'.repeat(n)}, ru: {start: 'Начать', menu: {end: 'Выйти', list: []}, found: {one: '{n} ракушка', few: '{n} ракушки', many: '{n} ракушек', other: '{n} ракушки'}, both: '{a} и {b}', by: () => '', only: '-'}, ar: {start: 'ابدأ'}};
const make = (o = {}) => { said.length = 0; return new Language(T, {storage: box(), ...o}); };
const tests = {
  'nearest language'() {
    const have = ['en', 'ja', 'zh-Hans', 'zh-Hant', 'pt-BR', 'es', 'sr-Latn'];
    for (const [w, r] of [['ja-JP', 'ja'], ['zh-TW', 'zh-Hant'], ['zh-HK', 'zh-Hant'], ['zh-CN', 'zh-Hans'], ['zh', 'zh-Hans'], ['pt-PT', 'pt-BR'], ['es-419', 'es'], ['en_GB', 'en'], ['EN-us', 'en'], ['sr', 'sr-Latn'], ['fr', null], ['x y', null], ['', null]]) assert.equal(nearest([w], have), r, w);
    assert.equal(nearest(['fr', 'ko', 'ja', 'en'], have), 'ja'); assert.equal(nearest(['zh-TW'], ['en', 'zh-CN']), 'zh-CN'); assert.equal(nearest(['en-GB'], ['en-US', 'en-GB']), 'en-GB');
  },
  'where the language comes from'() {
    player('ja-JP', 'en-US'); assert.equal(make().current, 'ja'); player('fr', 'ru-RU'); assert.equal(make().current, 'ru'); player('fr'); assert.equal(make().current, 'en');
    const s = box(); make({storage: s}).use('ru'); player('ja'); assert.equal(make({storage: s}).current, 'ru', 'remembered'); assert.equal(make({storage: s, name: 'other'}).current, 'ja', 'by another name'); assert.equal(make({storage: s, language: 'ar'}).current, 'ar');
    globalThis.location = {search: '?lang=ar'}; assert.equal(make({storage: s}).current, 'ar'); delete globalThis.location; const broken = {getItem() { throw Error(); }, setItem() { throw Error(); }}; assert.equal(make({storage: broken}).use('en').current, 'en'); assert.equal(make({storage: null}).use('ru').current, 'ru');
  },
  'texts'() {
    player('en'); const l = make(), {t} = l; assert.equal(t('start'), 'Start'); assert.equal(t('menu.end'), 'Quit'); assert.deepEqual(t('menu.list'), ['a', 'b']); assert.equal(t('menu.list.1'), 'b'); assert.equal(t('both', {a: 1, b: 'x {a}'}), '1 and x {a}'); assert.equal(t('by', 3), 'xxx');
    assert.deepEqual([0, 1, 2, 1234].map(n => t('found', {n})), ['0 shells', '1 shell', '2 shells', '1,234 shells']); assert.equal(t('found', 1), '1 shell'); assert.equal(t('found', {count: 1, n: 1}), '1 shell');
    l.use('ru'); assert.deepEqual([1, 2, 5, 21, 22, 111].map(n => t('found', {n})), ['1 ракушка', '2 ракушки', '5 ракушек', '21 ракушка', '22 ракушки', '111 ракушек']); assert.equal(said.length, 0);
    assert.equal(t('both', {a: new Date(2026, 11, 26), b: 0}), '26.12.2026 и 0'); assert.equal(new Language({de: {a: '{n} {m}'}}, {storage: null}).t('a', {n: 1234.5, m: -1}), '1.234,5 -1');
  },
  'what is missing'() {
    player('ja'); const l = make(), {t} = l; assert.equal(t('only'), 'here'); assert.equal(t('only'), 'here'); assert.equal(said.length, 1); assert.match(said[0], /^LANGUAGE_MISSING: ja has no text 'only'/);
    assert.equal(t('nothing.at.all'), 'nothing.at.all'); assert.match(said[1], /no language has/); assert.equal(t('both', {a: 1}), '{b}と1'); assert.match(said[2], /^LANGUAGE_VALUE/); assert.equal(t('toString'), 'toString'); assert.equal(t('constructor.name'), 'constructor.name');
    l.use('en'); said.length = 0; assert.equal(t('found'), '{n} shells'); assert.match(said[0], /^LANGUAGE_NUMBER/); assert.throws(() => l.use('fr'), /LANGUAGE_UNKNOWN: fr; there are en, ja, ru, ar/);
    assert.throws(() => new Language({}), /LANGUAGE_TEXTS/); assert.throws(() => new Language({en: 'x'}), /LANGUAGE_TEXTS/); assert.throws(() => new Language({en: {}, 'not a code': {}}, {storage: null}), /LANGUAGE_CODE: not a code/);
  },
  'changed while the game runs'() {
    player('en'); const l = make(), e = {textContent: '', setAttribute(k, v) { this[k] = v; }}, got = []; l.put(e, 'found', {n: 2}); l.put(e, 'start', undefined, 'title'); const end = l.onChange(c => got.push(c)); assert.equal(e.textContent, '2 shells');
    l.use('ja'); assert.equal(e.textContent, '貝 2 個'); assert.equal(e.title, 'はじめる'); l.put(e, 'found', {n: 5}); assert.equal(e.textContent, '貝 5 個'); l.use('ja'); l.use('ru'); assert.equal(e.textContent, '5 ракушек'); end(); l.use('en'); assert.deepEqual(got, ['ja', 'ru']); assert.equal(l._places.size, 1);
  },
  'the menu and the direction'() {
    player('ar-EG'); const l = make(); assert.equal(l.current, 'ar'); assert.equal(l.direction, 'rtl'); assert.deepEqual(l.list.map(x => x.name), ['English', '日本語', 'Русский', 'العربية']); assert.deepEqual(l.list.filter(x => x.current).map(x => x.code), ['ar']); assert.equal(l.use('en').direction, 'ltr');
    assert.equal(new Language({he: {}}, {storage: null}).direction, 'rtl'); assert.equal(new Language({'az-Arab': {}}, {storage: null}).direction, 'rtl'); assert.equal(new Language({ur: {}}, {storage: null}).direction, 'rtl');
  },
  'the tables'() {
    const bad = {en: {a: 'x {n}', b: {one: '1', other: '{n}'}, c: {d: 'e'}, g: 'g'}, ja: {a: 'x {m}', b: '{n}', c: {d: 'e'}, f: 'f'}, ru: {a: '{n}', b: {one: '{n}', other: '{n}'}, c: {}, g: 'g'}, fr: {a: '{n}', b: {one: 'un', other: '{n}'}, c: {d: '-'}, g: 'g'}};
    assert.deepEqual(new Language(bad, {storage: null}).check(), [{language: 'ja', key: 'a', problem: 'places', names: ['n', 'm']}, {language: 'ja', key: 'g', problem: 'missing'}, {language: 'ja', key: 'f', problem: 'extra'}, {language: 'ru', key: 'b', problem: 'plural', forms: ['few', 'many']}, {language: 'ru', key: 'c.d', problem: 'missing'}]);
  },
  'words without spaces'() {
    const th = 'คุณพบเปลือกหอยสามชิ้น'; const p = pieces(th); assert(p.length > 3 && p.join('') === th, p.join('|')); assert.deepEqual(pieces('abc ' + th + '! ok').slice(0, 2), ['abc', ' ']); assert(pieces(th + '!').at(-1).endsWith('!') && pieces(th + '!').at(-1).length > 1);
    assert.equal(pieces('hello').length, 1); for (const t of ['អ្នកបានរកឃើញ', 'ເຈົ້າພົບເປືອກ']) assert(pieces(t).length > 1, t);
  },
};
let bad = 0; for (const [name, f] of Object.entries(tests)) if (name.includes(only)) try { await f(); console.log('ok   ' + name); } catch (e) { bad++; console.log('FAIL ' + name + '\n     ' + e.stack.split('\n').slice(0, 9).join('\n     ')); }
console.log(bad ? `JS_LANGUAGE FAIL ${bad}` : 'JS_LANGUAGE PASS'); process.exit(bad ? 1 : 0);
