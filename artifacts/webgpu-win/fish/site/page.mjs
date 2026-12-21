import * as school from '/school.js'
import * as world from '/world.js'
import {install, stats} from './measure.mjs'

const query = new URLSearchParams(location.search)
const mode = query.get('offload') || 'js'
const measure = query.get('measure') === '1'
function show(result) {
  const text = JSON.stringify(result,null,2)
  window.result = JSON.parse(text)
  console.log(text)
  const output = document.createElement('pre')
  output.style.cssText = 'position:fixed;top:0;right:0;max-width:48vw;max-height:60vh;overflow:auto;color:white;background:#001829dd;padding:12px;font:12px monospace'
  output.textContent = text
  document.body.append(output)
}
async function loadWasm() {
  const script = document.createElement('script')
  script.src = '/Fish.js'
  await new Promise((resolve,reject)=>{
    script.onload = resolve
    script.onerror = () => reject(Error('Fish.js を読めません'))
    document.head.append(script)
  })
  return window.createFish()
}

function observe(run) {
  const warm = 64, ticks = 600, frameMs = [], intervalMs = []
  const state = () => ({visibilityState:document.visibilityState,hasFocus:document.hasFocus()})
  const changes = [{tick:0,...state()}]
  let i = 0, last
  const changed = () => changes.push({tick:i,...state()})
  document.addEventListener('visibilitychange',changed)
  window.addEventListener('focus',changed)
  window.addEventListener('blur',changed)
  const request = window.requestAnimationFrame
  function stop() {
    window.requestAnimationFrame = request
    document.removeEventListener('visibilitychange',changed)
    window.removeEventListener('focus',changed)
    window.removeEventListener('blur',changed)
  }
  window.requestAnimationFrame = callback => request.call(window,function(...args) {
    const before = run.tick
    const t = performance.now()
    try {
      const value = callback.apply(this,args)
      if (before === run.tick || i >= warm+ticks) return value
      if (run.tick !== before+1 || before !== i) throw Error('フレームと tick の対応が不正です')
      if (i >= warm) {
        frameMs.push(performance.now()-t)
        intervalMs.push(t-last)
      }
      last = t
      i++
      if (i === warm) run.start()
      if (i === warm+ticks) {
        stop()
        const data = run.finish(ticks)
        show({ok:!data.verify || (data.verify.pass && data.verify.calls === (180+i)*6),
          ...state(), changes, initial:180, warm, frameMs:stats(frameMs), intervalMs:stats(intervalMs),
          fps:1000*ticks/stats(intervalMs).sum, ...data})
      }
      return value
    } catch (e) {
      stop()
      show({ok:false,error:String(e),tick:i})
      throw e
    }
  })
}

try {
  if (mode !== 'js' || measure) {
    const wasm = mode === 'js' ? null : await loadWasm()
    const run = install(mode,school,world,wasm)
    if (measure) observe(run)
    if (run.verify) window.fishVerify = run.verify
  }
  await import('/index.js')
} catch (e) {
  show({ok:false,error:String(e)})
  throw e
}
