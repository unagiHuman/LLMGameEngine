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
} else {
  document.getElementById('help')?.remove()
}
if (gpu) install(gpu, sim => { pending = sim.submit().catch(fail) })
await import('./index.js')
