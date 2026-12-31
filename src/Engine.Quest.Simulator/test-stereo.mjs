import assert from 'node:assert/strict'
import {readFileSync} from 'node:fs'
const queue=[]
globalThis.requestAnimationFrame=f=>queue.push(f)
Object.defineProperty(globalThis,'navigator',{get(){throw Error('Native input must not access a browser runtime')}})
await import('./native-input.mjs')
assert.equal(engineReady(),'no')
const trace=[]
const callbacks = {
  update(frame){trace.push(frame.left.trigger,frame.right)},
  renderEye(view){trace.push(view.eye)},
  blur(){trace.push('blur')},
  stats:{updates:1}
}
EngineXR.register(callbacks)
assert.equal(engineReady(),'yes')
assert.throws(()=>EngineXR.register({update(){},renderEye(){}}))
engineUpdate(JSON.stringify({left:{trigger:.8},right:null}))
for(const eye of [0,1]){engineEye(JSON.stringify({eye}));queue.shift()()}
assert.equal(engineStereoReady(),'no')
callbacks.renderStereo=(left,right)=>trace.push([left.eye,right.eye])
assert.equal(engineStereoReady(),'yes')
engineStereo(JSON.stringify([{eye:0},{eye:1}]))
assert.equal(queue.length,1)
queue.shift()()
engineBlur()
assert.deepEqual(trace,[.8,null,0,1,[0,1],'blur'])
assert.equal(JSON.parse(engineStats()).updates,1)
for(const file of ['native-input.mjs','../../assets/templates/js-three/src/index.js']){
  assert.doesNotMatch(readFileSync(new URL(file,import.meta.url),'utf8'),/(?:navigator|renderer)\.xr\b|XRWebGLLayer|requestSession\(/)
}
console.log('Native frame, two eyes, disconnected hand and blur passed')
