import assert from 'node:assert/strict'
import { Matrix4, Vector3, Quaternion } from '../../third_party/three/r174/build/three.module.js'

const queue=new Map()
let id=0
globalThis.requestAnimationFrame=fn=>{queue.set(++id,fn);return id}
globalThis.cancelAnimationFrame=k=>queue.delete(k)
await import('./quest.mjs')
const xr=navigator.xr
assert.equal(await xr.isSessionSupported('immersive-ar'),false)
await assert.rejects(xr.requestSession('immersive-vr',{requiredFeatures:['hand-tracking']}))
const session=await xr.requestSession('immersive-vr')
await assert.rejects(xr.requestSession('immersive-vr'))
const local=await session.requestReferenceSpace('local')
await assert.rejects(session.requestReferenceSpace('bounded-floor'))
const eyes=[-1,1].map(i=>[.032*i,0,0,0,0,0,1,-.8+.05*i,.8+.05*i,-.8,.8])
const layer=new XRWebGLLayer(session,{drawingBufferWidth:1680,drawingBufferHeight:880})
const events=[]
for(const name of ['selectstart','selectend','select','squeezestart','squeezeend','squeeze','inputsourceschange','end'])
  session.addEventListener(name,()=>events.push(name))
function tick(trigger,grip) {
  const p=[.25,0,-.4,0,0,0,1,trigger,grip,-.2,.7,1,0,1,.3,.1,-.5,0,Math.SQRT1_2,0,Math.SQRT1_2]
  questPose(JSON.stringify({eyes,hands:[p,p]}))
  const key=session.requestAnimationFrame((t,frame)=>{
    const views=frame.getViewerPose(local).views
    assert.equal(views.length,2)
    assert.equal(layer.getViewport(views[1]).x,840)
    assert.ok(views[0].projectionMatrix[8]<views[1].projectionMatrix[8])
    const [left,right]=session.inputSources
    assert.equal(right.handedness,'right')
    assert.deepEqual(left.gamepad.axes,[0,0,-.2,.7])
    assert.deepEqual(left.gamepad.buttons.map(b=>b.pressed),[trigger>.5,grip>.5,false,true,true,false])
    assert.equal(frame.getPose(left.targetRaySpace,local).transform.matrix[12],.25)
    const expected=new Matrix4().compose(new Vector3(.3,.1,-.5),new Quaternion(...p.slice(17)),new Vector3(1,1,1))
    assert.deepEqual(frame.getPose(left.gripSpace,local).transform.matrix,new Float32Array(expected.elements))
  })
  const fn=queue.get(key);queue.delete(key);fn(1)
}
tick(0,0);tick(1,1);tick(1,1);tick(0,0)
for(const name of ['selectstart','selectend','select','squeezestart','squeezeend','squeeze'])
  assert.equal(events.filter(e=>e===name).length,2)
questBlur()
assert.equal(session.inputSources.length,0)
tick(0,0)
session.requestAnimationFrame(()=>assert.fail('stale callback'))
await session.end()
assert.equal(queue.size,0)
assert.equal(events.at(-1),'end')
await (await xr.requestSession('immersive-vr')).end()
console.log('Stereo, pose, analog inputs, simultaneous events, focus and restart passed')
