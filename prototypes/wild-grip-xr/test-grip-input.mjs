// Run against the SDK's installed three.js in the simulator fixture.
import assert from 'node:assert/strict';
import {readFileSync} from 'node:fs';
import {pathToFileURL} from 'node:url';
import {resolve} from 'node:path';
const three=await import(pathToFileURL(resolve(process.argv[2]||'traces','node_modules/three/build/three.module.js')));
const {Vector3,Quaternion}=three;
const code=readFileSync(new URL('./wild-src/grip.js',import.meta.url),'utf8');
const Grip=Function('three',code.replace("from 'three'","=three").replace('import','const').replaceAll('export ','')+';return Grip')(three);
const g=new Grip(), origin=new Vector3(),view=new Float32Array(56);
view[0]=1;view[38]=1;
const reply=new Array(32).fill(0);reply[26]=1;
function pose(z=0,squeeze=.9,q=new Quaternion(),trigger=0){
  const grip=[0,0,z,...q.toArray()];
  return {grip,aim:grip,squeeze,trigger};
}
const update=(r,l=null,focused=true)=>g.update([r,l],focused,origin,view,reply,false);
assert.equal(update(pose())[0],1);
reply[0]=reply[1]=1;
const turned=update(pose(0,.48,new Quaternion().setFromAxisAngle(new Vector3(0,1,0),Math.PI/2)));
assert(Math.abs(turned[10]+.055)<1e-5 && Math.abs(turned[12]-.055)<1e-5);
assert.equal(update(pose(.08),pose(0,0,undefined,.9))[13],1);
assert(Math.abs(g.mark.z-.035)<1e-5);
assert.equal(update(pose(.08),pose(0,0,undefined,.9))[20],1);
assert.equal(update(pose(.08),pose(0,0,undefined,0))[13],0);
assert.equal(update(pose(.08),pose(0,0,undefined,.9))[20],2);
assert.equal(update(null,null,false)[0],0);
assert(!g.mark&&!g.correction&&!g.tool);
assert.equal(update(pose())[0],0);
update(pose(0,0));
assert.equal(update(null,pose())[0],2);
assert.equal(update(null,pose(.22))[0],0);
assert.equal(update(null,pose(.22))[0],0);
update(null,pose(.22,0));
assert.equal(update(null,pose(NaN))[0],0);
console.log('Grip transitions, depth, wrist rotation, knife, focus, jump and NaN handling passed');

// A valid panel press gives one click, even if held across many updates.
// Moving outside, releasing or losing focus must not generate a pulse.
const entry=readFileSync(new URL('./wild-src/index.js',import.meta.url),'utf8');
const {panelHit}=await import(pathToFileURL(resolve(process.argv[2]||'traces','src/xr-interaction.js')));
const clicks=[],stats={presses:0}, oldXR=globalThis.EngineXR;
const input=Function('three','origin','panelHit','scene','page','stats',
  'const {Matrix4,Vector3,Quaternion}=three;'+
  entry.slice(entry.indexOf('const v=()=>'),entry.indexOf('let lastReset='))+
  ';return input')(three,origin,panelHit,{view},{pointer(){}},stats);
try{
  globalThis.EngineXR={pulse(...args){clicks.push(args);}};
  const press=pose(0,0,undefined,.9);
  input(press,0,false);
  input(pose(0,0,new Quaternion(0,1,0,0),.9),0,true);
  assert.equal(clicks.length,0);
  input(press,0,true);
  input(press,0,true);
  input(pose(0,0),0,true);
  input(press,1,true);
  input(null,1,false);
  assert.deepEqual(clicks,[['right',.12,12],['left',.12,12]]);
  globalThis.EngineXR={};
  input(press,1,true);
  assert.equal(stats.presses,3);
}finally{globalThis.EngineXR=oldXR;}
console.log('Panel haptics, held trigger, release, focus and missing haptic support passed');
