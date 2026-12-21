// Test the page's frame counters and JSON handoff with a synthetic scheduler.
// No renderer, browser, HTTP request or real focus/visibility observation.
import {registerHooks} from 'node:module'
import assert from 'node:assert/strict'
import {scenario} from './scenario.mjs'
const mode = process.argv[2]
const wasm = mode === 'js' ? null : await (await import('../out/browser-wasm/site/Fish.js')).default()
registerHooks({
  resolve(name,context,next) {
    if (name === '/index.js') return {shortCircuit:true,url:'data:text/javascript,globalThis.begin()'}
    if (name === '/school.js' || name === '/world.js')
      return {shortCircuit:true,url:new URL('../game/src'+name,import.meta.url).href}
    return next(name,context)
  }
})
let pending, shown, logged
globalThis.window = globalThis
globalThis.location = {search:'?offload='+mode+'&measure=1'}
globalThis.addEventListener = globalThis.removeEventListener = ()=>{}
globalThis.requestAnimationFrame = fn => {pending=fn}
globalThis.document = {
  visibilityState:'synthetic',hasFocus:()=>false,
  addEventListener,removeEventListener,createElement:()=>({style:{}}),
  head:{append(script){assert.equal(script.src,'/Fish.js'); script.onload()}},
  body:{append(pre){shown=pre.textContent}}
}
globalThis.createFish = async ()=>wasm
globalThis.begin = () => {
  const step = scenario()
  for (let i=-180;i<0;i++) step(i)
  let tick = 0
  function frame() { step(tick++); requestAnimationFrame(frame) }
  requestAnimationFrame(frame)
}
const log = console.log
console.log = text => {logged=text}
await import('../site/page.mjs')
for (let i=0;i<664;i++) pending()
assert.equal(shown,logged)
assert.deepEqual(JSON.parse(shown),window.result)
assert.equal(result.ok,true)
assert.equal(result.mode,mode)
assert.equal(result.ticks,600)
for (const m of Object.values(result.methods)) assert.equal(m.calls,1200)
if (mode==='verify') assert.equal(result.verify.calls,5064)
pending()
assert.equal(shown,logged)
assert.deepEqual(JSON.parse(shown),window.result)
log({synthetic:true,mode,ok:result.ok,ticks:result.ticks,verified:result.verify?.calls})
