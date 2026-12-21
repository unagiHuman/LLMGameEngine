import {School} from './school.js'
import {prepare} from './gpu/device.js'

const query = new URLSearchParams(location.search)
const requested = query.get('offload') || 'auto'
let gpu, reason = ''
if (requested === 'js') {
  reason = 'URL で JS を指定'
} else {
  try {
    gpu = await prepare(false)
  } catch (error) {
    reason = String(error)
  }
}

function install(gpu, submit) {
  const schools = []
  let sim
  // INSERT SCHOOL HOOK
}

let pending, busy = false, previous
function fail(error) {
  if (reef.error) return
  reef.error = String(error)
  console.error(error)
  if (badge) badge.textContent = '停止 · ' + reef.error
}
const reef = window.reefSchool = {
  requested, mode:gpu ? 'gpu' : 'js', reason, lag:gpu ? 1 : 0, adapter:gpu?.info,
  ticks:0, skipped:0, warming:!!gpu, ready:() => pending,
  async frame(ms, render) {
    if (reef.error) return
    if (busy) { reef.skipped++; return }
    busy = true
    const start = performance.now()
    try {
      if (gpu) await pending
      if (reef.error) return
      await render(ms)
      reef.ticks++
      reef.onFrame?.(performance.now() - start, start - previous)
      previous = start
    } catch (error) {
      fail(error)
    } finally {
      busy = false
    }
  }
}
const label = gpu ? 'GPU · WebGPU 計算（1 tick 遅れ）' : 'JS · ' + reason
console.info('ReefSchool ' + label)
let badge
if (query.get('ui') !== '0') {
  badge = document.createElement('div')
  badge.id = 'reef-mode'
  badge.style.cssText = 'position:fixed;z-index:10;right:10px;top:10px;padding:4px 8px;' +
    'font:12px/1.5 system-ui;color:#e2f7ff;background:#001829cc;border-radius:4px;' +
    'max-width:70vw;overflow-wrap:anywhere;pointer-events:none'
  badge.textContent = label
  document.body.append(badge)
  addControls()
} else {
  document.getElementById('help')?.remove()
}
// On itch.io the game runs in a cross-origin iframe: keys reach it only after it has focus. Buttons switch views
// without keys (index.js listens for keydown on window), and a hint asks for a click while the page has no focus.
function addControls() {
  const press = key => {
    window.dispatchEvent(new KeyboardEvent('keydown', {key}))
    window.dispatchEvent(new KeyboardEvent('keyup', {key}))
  }
  const bar = document.createElement('div')
  bar.id = 'reef-views'
  bar.style.cssText = 'position:fixed;z-index:10;left:10px;bottom:34px;display:flex;gap:6px;flex-wrap:wrap'
  for (const [key, name] of [['1','default'],['2','hero'],['3','sand'],['4','up'],['5','school'],['0','free camera']]) {
    const b = document.createElement('button')
    b.textContent = key + ' ' + name
    b.style.cssText = 'font:12px/1.4 system-ui;color:#e2f7ff;background:#001829cc;border:1px solid #5fa8c8;' +
      'border-radius:4px;padding:3px 8px;cursor:pointer'
    b.addEventListener('click', () => { window.focus(); press(key); b.blur() })
    bar.append(b)
  }
  document.body.append(bar)
  const hint = document.createElement('div')
  hint.id = 'reef-focus'
  hint.textContent = 'Click the picture to use the keys (1-5, 0, W/A/S/D/Q/E)'
  hint.style.cssText = 'position:fixed;z-index:10;left:50%;top:50%;transform:translate(-50%,-50%);padding:8px 14px;' +
    'font:14px/1.5 system-ui;color:#e2f7ff;background:#001829cc;border-radius:6px;pointer-events:none'
  document.body.append(hint)
  const update = () => { hint.style.display = document.hasFocus() ? 'none' : 'block' }
  window.addEventListener('pointerdown', () => { window.focus(); setTimeout(update, 0) })
  window.addEventListener('focus', update)
  window.addEventListener('blur', update)
  update()
}

if (gpu) install(gpu, sim => { pending = sim.submit().catch(fail) })
await import('./index.js')
