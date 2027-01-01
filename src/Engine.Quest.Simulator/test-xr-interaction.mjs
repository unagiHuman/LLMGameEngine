import assert from 'node:assert/strict'
import {ToolGrip,grabPoint,panelHit,sweepSphere} from '../Engine.Js/js/xr-interaction.mjs'
import './native-input.mjs'
const near=[0,0,-.12], center=[0,0,-.6], dir=[0,0,-1]
const hand={point:near,origin:[0,0,0],direction:dir,squeeze:1}
const tool={origin:[0,0,0],direction:dir,trigger:0}
const target={point:near,center,radius:.04,reach:2,contactRadius:.03,toolLength:.12,key:1}
assert.deepEqual(panelHit([0,0,0],dir,1,1,.5),[.5,.5])
assert.equal(panelHit([0,0,0],[0,1,0],1,1,.5),null)
assert.equal(grabPoint(hand,near,.04).distance,0)
assert.equal(grabPoint(hand,center,.04,2).distance,.6)
assert.equal(grabPoint(hand,center,.04,.3),null)
assert.equal(grabPoint(hand,[1,0,-.5],.04,2),null)
assert.equal(sweepSphere(near,near,near,.1),null)
assert.equal(sweepSphere([0,0,0],[.1,0,0],center,.03),null)
const grip=new ToolGrip()
const sample=()=>grip.update(hand,tool,target)
assert.equal(sample().id,1)
tool.origin=[-.06,0,0]; tool.trigger=1
assert.equal(sample().contact,undefined)
tool.origin=[.06,0,0]
assert.ok(Math.abs(sample().contact.distance-.06)<1e-7)
tool.origin=[-.2,0,0]
assert.equal(sample().down,false)
assert.equal(sample().down,false)
assert.equal(grip.update(null,tool,target),null)
assert.equal(sample(),null)
hand.squeeze=0;sample();hand.squeeze=1
assert.equal(sample().down,false)
hand.point=[1,0,0];assert.equal(sample(),null)
hand.point=near;assert.equal(sample(),null)
hand.squeeze=0;sample();hand.squeeze=1;sample()
target.key++;assert.equal(sample(),null)
EngineXR.register({update(f){if(f.tap){EngineXR.pulse('left',2,1000);EngineXR.pulse('right',.5,25)}},renderEye(){}})
assert.equal(engineUpdate('{"focused":true,"tap":true}'),'[1,250,0.5,25]')
assert.equal(engineUpdate('{"focused":true}'),'')
assert.equal(engineUpdate('{"focused":false,"tap":true}'),'')
assert.equal(EngineXR.pulse('left',1,40),false)
console.log('XR interaction OK')
