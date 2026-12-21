import {readFileSync, readdirSync, mkdirSync, writeFileSync} from 'node:fs'
import {fileURLToPath} from 'node:url'
import {dirname, join, resolve} from 'node:path'
import {gzipSync} from 'node:zlib'
import {execFileSync} from 'node:child_process'
import {createHash} from 'node:crypto'
import {bind} from '../fish/bindings.mjs'

const here = dirname(fileURLToPath(import.meta.url))
const root = join(here, 'out/ReefSchool')
const zip = root + '.zip'
const read = path => readFileSync(resolve(here, path))
const source = path => read(path).toString().replaceAll('\r\n', '\n')
const game = '../fish/game/src/'
const compute = '../fish-compute/'
const files = new Map()
function put(path, data) {
  if (!/^[\w.-]+(\/[\w.-]+)*$/.test(path) || path.includes('..') || files.has(path))
    throw Error('出力名が不正です ' + path)
  files.set(path, Buffer.from(data))
}
function replace(text, from, to) {
  if (text.split(from).length !== 2) throw Error('変更箇所が一意ではありません ' + from)
  return text.replace(from, () => to)
}

let html = replace(source(game + 'index.html'), '</head>', '  <link rel="icon" href="data:,">\n</head>')
html = replace(html, '0 free camera (drag to look, W/A/S/D/Q/E to move)',
  'drag to look around · 0 free camera (W/A/S/D/Q/E to move)')
put('index.html', replace(html,
  '<script type="module" src="./index.js"></script>',
  '<script type="importmap">{"imports":{"three":"./three/r174/build/three.module.js"}}</script>\n' +
  '  <script type="module" src="./page.js"></script>'))

let entry = source(game + 'index.js')
for (const [from, to] of [
  ['function simulate(dt, t)', 'async function simulate(dt, t)'],
  ['small.write(shadeGrid, dt);', 'small.write(shadeGrid, dt);\n    if (reef.warming) await reef.ready();'],
  ['simulate(dt, tBase -', 'await simulate(dt, tBase -'],
  ['renderer.setAnimationLoop((ms) => {', 'reef.warming = false;\nrenderer.setAnimationLoop(ms => reef.frame(ms, async (ms) => {'],
  ['    simulate(dt, t);', '    await simulate(dt, t);'],
  ['post.finish(renderer, camera, t);\n});', 'post.finish(renderer, camera, t);\n}));']
]) entry = replace(entry, from, to)
// Controls in the browser (an itch.io or artifact iframe):
// - keys are tracked by e.code (KeyW...), so Shift, Caps Lock or an input method cannot leave a different name on
//   keyup than on keydown, and every held key is dropped when the page loses focus or is hidden (a keyup that happens
//   outside the frame never arrives, which left W/A/S/D moving the free camera without end);
// - a drag captures the pointer and ends when no button is held, so releasing outside the frame cannot keep it on;
// - every view can be turned with the mouse: the fixed views keep their own camera path and add the dragged turn,
//   which resets when a view key or button is pressed.
entry = replace(entry,
  "const free = { pos: new THREE.Vector3(-13, -8.5, 13), yaw: -0.75, pitch: -0.12 };",
  "const free = { pos: new THREE.Vector3(-13, -8.5, 13), yaw: -0.75, pitch: -0.12 };\n" +
  "/** The mouse turn added to a fixed view (radians). */\n" +
  "const look = { yaw: 0, pitch: 0 };")
entry = replace(entry, "    camera.position.y = Math.min(camera.position.y, -0.6);\n", `    if (view !== 'free' && (look.yaw !== 0 || look.pitch !== 0)) {
        const d = camTarget.clone().sub(camera.position), len = d.length();
        const yaw = Math.atan2(d.x, -d.z) + look.yaw;
        const pitch = Math.max(-1.45, Math.min(1.45, Math.asin(d.y / len) + look.pitch));
        camTarget.set(Math.sin(yaw) * Math.cos(pitch), Math.sin(pitch), -Math.cos(yaw) * Math.cos(pitch)).multiplyScalar(len).add(camera.position);
    }
    camera.position.y = Math.min(camera.position.y, -0.6);
`)
{
  const from = entry.indexOf('const keys = new Set();')
  const to = entry.indexOf("function moveFree(dt) {")
  if (from < 0 || to < from || entry.indexOf('const keys = new Set();', from + 1) >= 0)
    throw Error('操作の処理を確認してください')
  entry = entry.slice(0, from) + `const keys = new Set();
// e.code names the physical key (the view buttons send only e.key)
const keyName = (e) => /^Key[A-Z]$/.test(e.code) ? e.code.slice(3).toLowerCase() : /^Digit\\d$/.test(e.code) ? e.code.slice(5) : String(e.key).toLowerCase();
window.addEventListener('keydown', (e) => {
    const k = keyName(e);
    keys.add(k);
    if (e.repeat)
        return;
    const i = '12345'.indexOf(k);
    if (i >= 0) {
        view = VIEWS[i];
        look.yaw = look.pitch = 0;
    }
    if (k === '0') {
        free.pos.copy(camera.position);
        const d = camTarget.clone().sub(camera.position).normalize();
        free.yaw = Math.atan2(d.x, -d.z);
        free.pitch = Math.asin(d.y);
        view = 'free';
    }
    if (k === 'h' && help)
        help.style.display = help.style.display === 'none' ? 'block' : 'none';
});
window.addEventListener('keyup', (e) => keys.delete(keyName(e)));
window.addEventListener('blur', () => keys.clear());
document.addEventListener('visibilitychange', () => { if (document.hidden) keys.clear(); });
let drag = null;
renderer.domElement.addEventListener('pointerdown', (e) => {
    if (e.button !== 0)
        return;
    drag = { x: e.clientX, y: e.clientY, id: e.pointerId };
    try { renderer.domElement.setPointerCapture(e.pointerId); } catch { }
});
const endDrag = (e) => { if (drag && e.pointerId === drag.id) drag = null; };
window.addEventListener('pointerup', endDrag);
window.addEventListener('pointercancel', endDrag);
window.addEventListener('blur', () => { drag = null; });
window.addEventListener('pointermove', (e) => {
    if (!drag || e.pointerId !== drag.id)
        return;
    if ((e.buttons & 1) === 0) {
        drag = null;
        return;
    }
    const dx = (e.clientX - drag.x) * 0.004, dy = (e.clientY - drag.y) * 0.004;
    drag.x = e.clientX;
    drag.y = e.clientY;
    if (view === 'free') {
        free.yaw += dx;
        free.pitch = Math.max(-1.4, Math.min(1.4, free.pitch - dy));
    } else {
        look.yaw += dx;
        look.pitch = Math.max(-1.2, Math.min(1.2, look.pitch - dy));
    }
});
` + entry.slice(to)
}
put('index.js', 'const reef = window.reefSchool;\n' + entry)

// Follow only the game's local imports and texture references.
function dependencies(text) {
  for (const [, path] of text.matchAll(/^import .+ from '\.\/([\w-]+\.js)';/gm)) {
    if (files.has(path)) continue
    const js = bind(path, source(game + path))
    put(path, js)
    dependencies(js)
  }
}
dependencies(entry)
for (const [, name] of files.get('seabed.js').toString().matchAll(/loadTex\('([\w-]+\.jpg)'\)/g)) {
  const path = 'assets/ground/' + name
  put(path, read(game + path))
}
for (const path of ['build/three.module.js', 'build/three.core.js', 'LICENSE'])
  put('three/r174/' + path, read('../fish/three/r174/' + path))

// SOURCE.txt lists the original repository. The prepared src copy omits its LICENSE.
const license = read(process.argv[2] ? resolve(process.argv[2]) :
  'C:/Users/tiger/UnityProj/games/reef-school-public/LICENSE')
if (!license.includes('MIT License') || !license.includes('2026 unagiHuman'))
  throw Error('ReefSchool の LICENSE を確認してください')
put('LICENSE', license)
put('gpu/school.wgsl', read(compute + 'gpu/school.wgsl'))
let device = source(compute + 'gpu/device.mjs')
for (const name of ['school', 'world'])
  device = replace(device, "from '/" + name + ".js'", "from '../" + name + ".js'")
device = replace(device, "fetch('/gpu/school.wgsl')", "fetch(new URL('./school.wgsl', import.meta.url))")
put('gpu/device.js', device)

// Keep the previous two-school dispatch and its order checks, without benchmark modes.
const main = source(compute + 'site/main.mjs')
const start = main.indexOf('  const order = ')
const end = main.indexOf('      if(cursor===0) {', start)
if (start < 0 || end < 0 || !main.slice(start, end).includes('cursor = (cursor+1)%6'))
  throw Error('前回の群れの呼び出し順を確認してください')
const hook = main.slice(start, end) + '      if (cursor === 0) submit(sim)\n    }\n  }'
put('page.js', replace(source('page.js'), '  // INSERT SCHOOL HOOK', hook))

mkdirSync(root, {recursive:true})
for (const name of readdirSync(root, {recursive:true, withFileTypes:true})) {
  if (name.isDirectory()) continue
  const path = join(name.parentPath, name.name).slice(root.length + 1).replaceAll('\\', '/')
  if (!name.isFile() || !files.has(path)) throw Error('出力先に未知のファイルがあります ' + path)
}
const sizes = []
for (const [path, data] of files) {
  mkdirSync(dirname(join(root, path)), {recursive:true})
  writeFileSync(join(root, path), data)
  sizes.push({path, bytes:data.length, gzip:gzipSync(data).length})
}
// Windows' own bsdtar: a GNU tar earlier on PATH (Git Bash) cannot write ZIP.
const tar = join(process.env.SystemRoot || 'C:\\Windows', 'System32', 'tar.exe')
execFileSync(tar, ['-a', '-cf', zip, ...files.keys()], {cwd:root, windowsHide:true})
const names = execFileSync(tar, ['-tf', zip], {encoding:'utf8', windowsHide:true})
  .trim().split(/\r?\n/)
if (names.join('\n') !== [...files.keys()].join('\n')) throw Error('ZIP の構成が一致しません')
const total = key => sizes.reduce((n, file) => n + file[key], 0)
const largest = key => sizes.reduce((a, b) => a[key] > b[key] ? a : b)
const archive = read(zip)
const summary = {count:files.size, bytes:total('bytes'), gzip:total('gzip'),
  largest:largest('bytes'), largestGzip:largest('gzip'), zipBytes:archive.length,
  zipSha256:createHash('sha256').update(archive).digest('hex')}
writeFileSync(join(here, 'out/sizes.json'), JSON.stringify({...summary, sizes}, null, 2) + '\n')
console.log(summary)
