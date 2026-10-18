import assert from 'node:assert/strict';
import {PlaybackGate,GameSaveStore,memoryStorage,withIsolatedGame,gameKey,GameInput,hostFocus} from '../src/Engine.Rendering.WebGpu/code-game-host.mjs';
const results=[];const check=(name,ok)=>{assert(ok,name);results.push({name,passed:true});};
let release;const wait=new Promise(r=>release=r);const errors=[];const gate=new PlaybackGate(e=>errors.push(String(e)));
check('keyboard code and virtual-key fallback agree',gameKey({code:'',key:'d'})==='KeyD'&&gameKey({code:'',key:'ArrowRight'})==='ArrowRight'&&gameKey({code:'KeyA',key:'q'})==='KeyA'&&gameKey({code:'F5',key:'F5'})===null);
check('text and trial fields retain Space, Backspace and movement keys',gameKey({code:'Space',target:{tagName:'TEXTAREA'}})===null&&gameKey({code:'Backspace',target:{tagName:'INPUT'}})===null&&gameKey({code:'ArrowUp',target:{tagName:'SELECT'}})===null&&gameKey({code:'KeyW',target:{isContentEditable:true}})===null);
gate.enqueue(()=>wait);const oldSpace=gate.enqueue(()=>gate.toggle(),{interactive:true});gate.focus(false);release();await oldSpace;
check('queued Space cannot resume after blur',!gate.running&&gate.paused&&gate.reason==='focus-lost');
gate.focus(true);check('focus regain requires explicit resume',!gate.running);await gate.enqueue(()=>gate.toggle(),{interactive:true});check('new explicit resume works',gate.running);
let unblock;const pending=new Promise(r=>unblock=r);let draws=0,disposed=false;
gate.enqueue(()=>pending);gate.enqueue(()=>{if(disposed)throw Error('disposed draw');draws++;});
const closing=gate.close(()=>{disposed=true;});gate.enqueue(()=>{throw Error('late draw');});unblock();await closing;
check('close invalidates reserved draws and rejects new reservations',draws===0&&disposed&&gate.phase==='closed'&&errors.length===0);
for(const injectFailure of [false,true]) {
 const user=memoryStorage(),identity={gameId:'lantern-trail',saveSchema:2,sourceHash:'source-a'},store=new GameSaveStore(user,identity);
 store.save('sentinel-player-progress');const before=user.getItem(store.key);let disposed=false;
 try{await withIsolatedGame(async()=>({dispose:()=>disposed=true}),async(_,privateStorage)=>{new GameSaveStore(privateStorage,identity).save('test-victory');if(injectFailure)throw Error('injected');});}catch(e){assert.equal(e.message,'injected');}
 check(`verification ${injectFailure?'failure':'success'} leaves normal save byte exact`,user.getItem(store.key)===before&&disposed);
 const edited=new GameSaveStore(user,{...identity,sourceHash:'different-cosmetics'});check('cosmetic Source hash does not change save lookup',edited.load()==='sentinel-player-progress');
 user.setItem(store.key,JSON.stringify({...identity,saveSchema:99,payload:'wrong'}));assert.throws(()=>store.load(),/SAVE_INCOMPATIBLE/);
}
const input=new GameInput(),live=new PlaybackGate();let refreshes=0;
input.down('KeyD',true);input.up('KeyD');check('short touch tap survives until next Tick',input.take().x===1&&input.take().x===0);
input.point(250,200,{left:50,top:100,width:400,height:200});input.press({x:10,y:-350,z:20},true,3);input.point(50,100,{left:50,top:100,width:400,height:200});
const click=input.take().primary;check('click freezes aim and sequence at down',click.sequence===1&&click.aim.x===10&&click.pointer.x===32768&&click.cameraRevision===3&&input.take().primary===null);
const originAim={x:6000,y:1000,z:0,origin:{x:0,y:1000,z:0}};input.press(originAim,true,4);originAim.origin.x=999;check('click owns the quantized launch origin as well as target',input.take().primary.aim.origin.x===0);
input.press({x:1,y:2,z:3},true);hostFocus(live,input,false,()=>refreshes++);hostFocus(live,input,true,()=>refreshes++);check('focus loss discards queued clicks and requires resume',input.take().primary===null&&!live.running);
await live.close(()=>{});hostFocus(live,input,false,()=>{throw Error('disposed state access');});hostFocus(live,input,true,()=>{throw Error('disposed state access');});check('focus after disposal never calls state',refreshes===2);
console.log(JSON.stringify({status:'passed',results},null,2));
