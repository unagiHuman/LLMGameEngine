// Makes out/ReefSchool-claude from out/ReefSchool (run export.mjs first): the same game for a Claude artifact page.
// The artifact page may load scripts only from its own files and a few CDNs, so three.js r174 comes from jsDelivr
// (the same release as the bundled copy) and the bundled three/ folder is left out. The page also gets the search
// description an artifact page needs.
import {cpSync, existsSync, readFileSync, rmSync, writeFileSync} from 'node:fs'
import {dirname, join} from 'node:path'
import {fileURLToPath} from 'node:url'

const here = dirname(fileURLToPath(import.meta.url))
const from = join(here, 'out', 'ReefSchool')
const to = join(here, 'out', 'ReefSchool-claude')
if (!existsSync(join(from, 'index.html'))) throw Error('out/ReefSchool がありません。先に node export.mjs を実行してください')
rmSync(to, {recursive:true, force:true})
cpSync(from, to, {recursive:true, filter:path => !path.startsWith(join(from, 'three'))})

const local = '{"imports":{"three":"./three/r174/build/three.module.js"}}'
const cdn = '{"imports":{"three":"https://cdn.jsdelivr.net/npm/three@0.174.0/build/three.module.js"}}'
const search = '  <meta name="claude:search" content="An underwater scene of a fish school swimming over sand and rocks, ' +
  'with light rays and caustics. Switch between five camera views with buttons or keys 1-5, or fly a free camera ' +
  'with the mouse and W/A/S/D/Q/E. Boids-style schooling, computed with WebGPU compute when available.">\n' +
  '  <meta name="viewport" content="width=device-width, initial-scale=1">\n'
let html = readFileSync(join(to, 'index.html'), 'utf8')
if (!html.includes(local)) throw Error('index.html の importmap が想定と違います')
html = html.replace(local, cdn).replace('  <title>ReefSchool</title>\n', '  <title>ReefSchool</title>\n' + search)
if (!html.includes('claude:search')) throw Error('index.html の title が想定と違います')
writeFileSync(join(to, 'index.html'), html)
console.log(to)
