import assert from 'node:assert/strict'
import fs from 'node:fs'
import * as THREE from '../../third_party/three/r174/build/three.module.js'
const src = fs.readFileSync(new URL('../../assets/templates/js-three/src/index.js', import.meta.url),'utf8')
const body = src.slice(src.indexOf('const vr ='),src.indexOf('const loading ='))
const scene = new THREE.Scene(), camera = new THREE.PerspectiveCamera(50,1,.1,100)
const box = new THREE.Mesh(new THREE.BoxGeometry(),new THREE.MeshStandardMaterial())
const frames = [], target = {questSimulator:true}
const renderer = {setScissorTest(){},setViewport(x,y,w,h){assert.equal(w,840);assert.equal(h,880)},setScissor(){},render(s,c){frames.push([c.position.x,c.projectionMatrix.elements[8]])}}
const render = Function('globalThis','THREE','scene','camera','box','controls','window','renderer',body+';return renderStereo')(target,THREE,scene,camera,box,{}, {innerWidth:1680,innerHeight:880},renderer)
for(const [a,b] of [[0,0],[1,0],[0,1],[1,1],[0,0],[null,null]]){
 const eyes=[-1,1].map(i=>[.032*i,0,0,0,0,0,1,-.8+.05*i,.8+.05*i,-.8,.8])
 target.questPose(JSON.stringify({eyes,hands:[a,b].map((v,i)=>v===null?null:[i,0,0,0,0,0,1,v])}))
 render()
 assert.equal(box.material.color.getHex(),a||b?0x40ee98:0xe2703a)
 assert.equal(scene.children[0].visible,a!==null)
 assert.equal(scene.children[1].visible,b!==null)
 assert.ok(frames.at(-2)[0]<frames.at(-1)[0])
 assert.ok(frames.at(-2)[1]<frames.at(-1)[1])
}
assert.equal(frames.length,12)
console.log('Stereo and trigger cases passed')
