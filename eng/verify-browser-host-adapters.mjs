// Pure transport/lifecycle fixtures. Real DOM/WebGPU/Web Audio are verified separately in Chrome.
import assert from 'node:assert/strict';import fs from 'node:fs';
import {BrowserHostInput,BrowserHostAudio} from './webgpu-sdk/game-host.mjs';
globalThis.window=new EventTarget();globalThis.document=Object.assign(new EventTarget(),{hidden:false,hasFocus:()=>true});
class Canvas extends EventTarget{
  width=1280;height=720;getBoundingClientRect(){return {left:10,top:20,width:640,height:360};}
  focus(){document.activeElement=this;}hasPointerCapture(){return false;}setPointerCapture(){}releasePointerCapture(){}
}
const checks=[];function check(ok,label){assert(ok,label);checks.push(label);}
const canvas=new Canvas();canvas.focus();let cancels=0,gestures=0;
const input=new BrowserHostInput(canvas,{cancelled:()=>cancels++,gesture:()=>gestures++});
function dispatch(type,values){const event=new Event(type,{cancelable:true});Object.assign(event,values);canvas.dispatchEvent(event);}
dispatch('keydown',{code:'Space',repeat:false});dispatch('keydown',{code:'Space',repeat:true});dispatch('keyup',{code:'Space',repeat:false});
let packet=input.take(0);check(packet.controls.length===2&&gestures===1,'DOM key repeats ignored; ordered down/up retained');
check(input.take(1).controls.length===0,'take transfers one owned input queue');
dispatch('pointerdown',{pointerType:'mouse',pointerId:2,button:0,clientX:30,clientY:40});
packet=input.take(2);check(packet.pointers[0].x===40&&packet.pointers[0].y===40,'CSS pointer maps to drawing-surface pixels');
dispatch('keydown',{code:'KeyW',repeat:false});window.dispatchEvent(new Event('blur'));packet=input.take(3);
check(cancels===1&&packet.controls.every(c=>c.value===0)&&packet.pointers[0].kind===4,'blur cancels held controls and pointer gestures');
for(let i=0;i<1026;i++)input.control(0,'KeyW',1);packet=input.take(4);
check(input.overflow===1&&packet.controls.length<1024,'overflow clears bounded queue');
for(let i=0;i<4098;i++)input.pointer({pointerType:'mouse',pointerId:1,clientX:20,clientY:30,button:0},0);packet=input.take(5);
check(input.overflow===2&&packet.pointers.length<4096,'pointer overflow cancels bounded queue');
input.dispose();dispatch('keydown',{code:'Space',repeat:false});check(input.take(6).controls.every(c=>c.value===0),'dispose detaches DOM listeners');
let closed=0,stops=0,mixed=0;const sources=[];
const context={state:'suspended',sampleRate:48000,currentTime:0,destination:{},async resume(){this.state='running';},async close(){closed++;this.state='closed';},
 createBuffer(channels,frames,rate){assert.equal(rate,48000);return {getChannelData:()=>new Float32Array(frames)};},
 createBufferSource(){const source={connect(){},disconnect(){},start(t){this.startTime=t;},stop(){stops++;}};sources.push(source);return source;}};
const audio=new BrowserHostAudio(frames=>{mixed+=frames;return new Int16Array(frames*2).fill(16384);},{contextFactory:()=>context});
audio.pump(true);check(mixed===0,'audio stays locked before gesture');await audio.unlock();audio.pump(true);
check(audio.blocks>0&&audio.blocks<=4&&audio.nonzero>0&&audio.next<.09,'gesture unlocks bounded PCM scheduling');
const before=mixed;audio.pump(true);check(mixed===before,'queued audio does not mix duplicate blocks');
context.state='suspended';audio.pump(false);check(audio.sources.size===0&&stops===sources.length,'inactive state stops scheduled audio even if device suspended');
context.state='running';context.currentTime=20;audio.pump(true);check(audio.next>20&&audio.next<20.09,'resume rebases device time without backlog');
await audio.dispose();await audio.dispose();check(closed===1&&audio.sources.size===0,'dispose closes AudioContext exactly once');
fs.mkdirSync(process.argv[2],{recursive:true});fs.writeFileSync(process.argv[2]+'/report.json',JSON.stringify({status:'passed',scope:'DOM and Web Audio adapter fixtures',checks},null,2));console.log(checks.length+' browser adapter fixture checks passed');
