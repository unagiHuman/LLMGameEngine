import options from './settings.js'
import {library, subject, fail} from './model.js'
import {panel} from './panel.js'

const {file, version, capture, shot} = options
const query = new URLSearchParams(location.search), measure = query.get('measure')
const book = await library(file)
const nodes = book.renderer === 'nodes'
const T = nodes ? await import('three/webgpu') : await import('three')
const renderer = nodes ? new T.WebGPURenderer({antialias:true, forceWebGL:true}) :
  new T.WebGLRenderer({antialias:true, preserveDrawingBuffer:true})
if (nodes) await renderer.init()
const canvas = renderer.domElement
document.body.append(canvas)
const names = Object.keys(book).filter(n => n !== 'renderer' &&
  (typeof book[n] === 'function' || book[n]?.isObject3D || book[n]?.glb || book[n]?.object))
const previous = capture ? null : JSON.parse(sessionStorage.getItem('model') || 'null')
const s = {name:options.name, state:options.state, view:options.view, compare:options.compare,
  yaw:options.yaw[0], pitch:options.pitch, zoom:1, angle:0, light:1, tone:options.tone,
  time:options.times[0], seed:1, playing:!shot, slow:false, ...shot, ...previous}
const tones = {aces:T.ACESFilmicToneMapping, agx:T.AgXToneMapping, neutral:T.NeutralToneMapping, none:T.NoToneMapping}
renderer.toneMapping = tones[s.tone]
if (shot && shot.version !== version) console.warn('MODEL_CHANGED source differs from saved shot')
let current, old, camera, frame, pane, busy = false
async function select(name, compare, reset = false) {
  if (!names.includes(name)) fail('EXPORT', name + ' (choose ' + names.join(', ') + ')')
  const next = await subject(T, renderer, book[name], s.seed)
  if (compare && !next.model.variants?.includes(compare)) fail('COMPARE', 'Choose ' + (next.model.variants || []))
  const other = compare ? await subject(T, renderer, book[name], s.seed, compare) : null
  current?.dispose(); old?.dispose()
  current = next; old = other
  s.name = name; s.compare = compare
  if (reset) {
    if (!current.model.gameCamera) s.view = 'orbit'
    if (!Object.hasOwn(current.states, s.state)) s.state = null
    s.time = 0; s.center = null; s.zoom = 1; s.matrices = null
  }
  s.state ||= current.model.initial || Object.keys(current.states)[0]
  if (!Object.hasOwn(current.states, s.state)) fail('STATE', s.state + ' (choose ' + Object.keys(current.states) + ')')
  if (s.view === 'game' && !current.model.gameCamera) fail('VIEW', 'This model has no gameCamera.')
  if (s.time < 0 || s.time >= current.states[s.state]) fail('TIME', 'Use 0 <= seconds < ' + current.states[s.state])
}
await select(s.name, s.compare)
const count = () => old ? 2 : 1
function snapshot() {
  return {...s, file, version, frame, time:frame / 60, playing:false, ...pane,
    matrices:{world:camera.matrixWorld.toArray(), projection:camera.projectionMatrix.toArray()},
    renderer:nodes ? 'nodes-webgl' : 'webgl'}
}
function label(text, left, top) {
  const el = document.createElement('div')
  el.style.cssText = 'position:absolute;left:'+left+'px;top:'+top+'px;background:#09131f;color:#cceeee;font:14px sans-serif;padding:5px 10px'
  el.textContent = text; document.body.append(el)
}
async function draw(x, top, width, height, labels = false) {
  const ratio = renderer.getPixelRatio()
  const y = nodes ? top : innerHeight - top - height
  const pixelHeight = Math.floor(height * ratio)
  pane = {width:Math.floor(width * ratio), height:pixelHeight,
    viewport:{width:canvas.width, height:canvas.height, top:nodes ? Math.floor(top * ratio)
      : canvas.height - pixelHeight - Math.floor(y * ratio)}}
  if (s.time < 0 || s.time >= current.states[s.state]) fail('TIME', 'Use 0 <= seconds < ' + current.states[s.state])
  frame = await current.pose(s)
  if (old) await old.pose(s)
  const fitting = !s.center && !s.matrices && s.view === 'orbit'
  camera = current.view(s, width / height)
  for (const item of old ? [old, current] : [current]) {
    const variant = item === old ? s.compare : 'current'
    renderer.setViewport(x, y, width, height)
    renderer.setScissor(x, y, width, height)
    // r174 skips the scissor box update for a full viewport (initial GL box is 300x150).
    renderer.setScissorTest(width !== innerWidth || height !== innerHeight)
    renderer.autoClear = true
    // Some instance pools reserve their full palette on the first visible draw.
    // Re-evaluate the same absolute pose before measuring the active instances.
    if (nodes && item.model.pose && !item.warm) {
      item.render(camera, false)
      await item.pose(s)
      if (item === current && fitting) {
        s.center = null
        camera = current.view(s, width / height)
      }
      item.warm = true
    }
    item.render(camera, measure === 'without')
    if (capture && !measure) {
      if (labels) label(variant+'   '+s.state+'   '+(frame/60).toFixed(3)+' s   '+(s.view === 'game' ? 'game' : s.yaw+'°'), x+6, top+6)
      console.log('MODEL_AT ' + JSON.stringify({...snapshot(), variant, x, top:shot ? 0 : top, ...item.measure()}))
    }
    x += width
  }
  renderer.setScissorTest(false)
}
function resize() {
  renderer.setPixelRatio(capture ? 1 : devicePixelRatio)
  renderer.setSize(innerWidth, innerHeight)
}
resize()
if (capture) {
  const cols = shot || measure ? 1 : options.yaw.length, rows = shot || measure ? 1 : options.times.length
  const width = Math.floor(innerWidth / (count()*cols)), height = Math.floor(innerHeight / rows)
  if (width < 1 || height < 1) fail('SIZE', 'Too many cells')
  for (let r = 0; r < rows; ++r) {
    if (!shot) s.time = options.times[r]
    for (let c = 0; c < cols; ++c) {
      if (!shot) s.yaw = options.yaw[c]
      if (shot?.viewport && !measure) {
        // Preserve the raster origin as well as the camera, including at fractional desktop DPI.
        await draw(0, shot.viewport.top, shot.width, shot.height)
      } else {
        await draw(c*width*count(), r*height, width, height, !shot && rows*cols*count() > 1)
      }
    }
  }
  if (measure) await renderer.setAnimationLoop(() => {
    renderer.setViewport(0,0,innerWidth,innerHeight)
    const target = query.get('variant') === 'current' ? current : old
    target.render(camera, measure === 'without')
  })
} else {
  const ui = panel(s, names, book, {
    async select(name, compare) {
      if (busy) return
      busy = true
      try { await select(name, compare, name !== s.name); ui.populate(current) }
      finally { busy = false }
    },
    save() { s.playing = false; save = true },
    changed() { dirty = true; s.matrices = null }
  })
  let dirty = true, save = false, last = null
  ui.populate(current)
  window.addEventListener('resize', () => { resize(); ui.layout(); dirty = true })
  await renderer.setAnimationLoop(async now => {
    const dt = last == null ? 0 : Math.max(0,Math.min(.08,(now-last)/1000))
    last = now
    if (busy || (!dirty && !s.playing && !save)) return
    busy = true
    try {
      dirty = false
      const duration = current.states[s.state]
      if (s.playing) s.time = (s.time + dt*(s.slow ? .25 : 1)) % duration
      const area = ui.area()
      await draw(0, area.top, Math.floor(area.width/count()), area.height)
      ui.sync(frame/60, duration)
      sessionStorage.setItem('model', JSON.stringify(s))
      if (save) {
        save = false
        console.log('MODEL_SAVE ' + JSON.stringify(snapshot()))
        ui.saved(file)
      }
    } finally { busy = false }
  })
}
