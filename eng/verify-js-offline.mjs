import test from 'node:test';
import assert from 'node:assert/strict';
import {installAudio} from '../src/Engine.Js.Game/js/audio.js';
test('offline sources stop polling after rendering', async () => {
  let polls=0; const win={};
  const audio=installAudio(win,{context:()=>0,info:()=>({sampleRate:48000}),post(){},time:()=>0,state(){},
    ended(){polls++;},render:()=>[new Float32Array([1]),new Float32Array([1])]});
  const ctx=new win.OfflineAudioContext(1,1,48000);
  const node=ctx.createConstantSource(); node.connect(ctx.destination); node.start();
  const buffer=await ctx.startRendering(); polls=0; audio.tick();
  assert.equal(polls,0); assert.equal(buffer.getChannelData(0)[0],1);
});
