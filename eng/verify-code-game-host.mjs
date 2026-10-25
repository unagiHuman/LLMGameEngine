import assert from 'node:assert/strict';
import {PlaybackGate,GameSaveStore,memoryStorage,withIsolatedGame,gameKey} from '../src/Engine.Rendering.WebGpu/code-game-host.mjs';
const results=[];const check=(name,ok)=>{assert(ok,name);results.push({name,passed:true});};
let release;const wait=new Promise(r=>release=r);const errors=[];const gate=new PlaybackGate(e=>errors.push(String(e)));
check('keyboard code and virtual-key fallback agree',gameKey({code:'',key:'d'})==='KeyD'&&gameKey({code:'',key:'ArrowRight'})==='ArrowRight'&&gameKey({code:'KeyA',key:'q'})==='KeyA'&&gameKey({code:'F5',key:'F5'})===null);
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
console.log(JSON.stringify({status:'passed',results},null,2));
