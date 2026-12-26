// node eng/verify-js-webgl2.mjs <product folder> [page ...]   (a built js-three game on a PC with a GPU; about half a minute)
// Runs src/Samples.ThreeJs/js/pages/webgl2 in the product's exe: one process per page. Chrome says OK to all of them. `known` is what the engine does not do yet:
// a line that is not in it fails, and so does one of it that has become OK (take it out then).
import fs from 'node:fs'; import os from 'node:os'; import path from 'node:path'; import {spawn} from 'node:child_process';
const known = {
  'api': ['missing methods', 'surface'],                                    // queries, transform feedback, sampler objects
  'initial-state': ['empty framebuffer'],                                   // checkFramebufferStatus says complete
  'masked-clear': ['clear', 'clearBufferfv'],                               // a clear under a partial colorMask: named once, writes all channels
  'mip-selection': ['incomplete is opaque black', 'base one'],              // an incomplete mip chain; TEXTURE_BASE_LEVEL
  'missing-varying': ['link', 'link refusal'],                              // links although the fragment stage reads what the vertex stage never writes
  'pack': ['THROW'],                                                        // rows with padding into a PIXEL_PACK_BUFFER: refused with an Error
  'reload-fail': ['THROW'],                                                 // it throws on purpose
  'row-major': ['T bytes', 'row 1 col 1'],                                  // a row_major matrix that is not square
  'shader-names': ['ES version 300'],                                       // __VERSION__ is 310
};
const [from, ...only] = process.argv.slice(2), exe = from && fs.readdirSync(from).find(f => f.endsWith('.exe')); if (!exe) throw Error('needs the folder of a built js-three game');
const pages = new URL('../src/Samples.ThreeJs/js/pages/webgl2/src/', import.meta.url), names = only.length ? only : fs.readdirSync(new URL('pages/', pages)).map(f => f.slice(0, -3)), tmp = fs.mkdtempSync(path.join(os.tmpdir(), 'js-webgl2-'));
const run = name => new Promise(done => {
  let text = ''; const p = spawn(path.join(tmp, exe), ['--capture', path.join(tmp, name + '.png'), '--frames', '45', '--size', '400x400', '--query', '?p=' + name], {cwd: tmp}), late = setTimeout(() => { text += '\nTIMEOUT'; p.kill(); }, 25000);
  for (const s of [p.stdout, p.stderr]) s.on('data', d => { text += d; }); p.on('close', code => { clearTimeout(late); done({name, code, text}); });
});
let bad = 0;
try {
  for (const f of fs.readdirSync(from)) if (f !== 'src' && f !== '.cache') fs.cpSync(path.join(from, f), path.join(tmp, f), {recursive: true}); fs.cpSync(pages, path.join(tmp, 'src'), {recursive: true});
  const rest = [...names]; await Promise.all(Array.from({length: 4}, async () => { for (let n; n = rest.shift();) {
    const r = await run(n), lines = r.text.split(/\r?\n/).filter(l => l.startsWith(n + ' ')), wrong = lines.map(l => l.slice(n.length + 1)).filter(l => / DIFF|^THROW/.test(l)).map(l => l.startsWith('THROW') ? 'THROW' : l.slice(0, l.indexOf(' DIFF')));
    const said = [...wrong.filter(w => !(known[n] ?? []).includes(w)).map(w => 'new: ' + w), ...(known[n] ?? []).filter(w => !wrong.includes(w)).map(w => 'now right, take it out of `known`: ' + w)];
    if (r.code !== 0) said.push(`exit ${r.code} ` + r.text.trim().split(/\r?\n/).pop()); if (!lines.length) said.push('it said nothing');
    if (said.length) { bad++; console.log(`  ${n}: ${said.join('; ')}\n    ${lines.join('\n    ')}`); }
  } }));
} finally { fs.rmSync(tmp, {recursive: true, force: true}); }
console.log(bad ? `JS_WEBGL2 FAIL: ${bad} of ${names.length} pages` : `JS_WEBGL2 PASS: ${names.length} pages`); process.exit(bad ? 1 : 0);
