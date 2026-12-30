import assert from 'node:assert/strict';
const lines=[];
console.error=console.warn=(...a)=>lines.push(a.join(' '));
globalThis.fetch=async()=>new Response('',{status:404});
globalThis.__media={make:()=>1};
const {page}=await import('../src/Engine.Js/js/page.js');
page({html:'',url:'http://localhost/',width:64,height:64});
for(const name of ['img','video','audio']){
  const el=document.createElement(name);
  el.src='https://USER_TEST:PASS_TEST@example.invalid/'+name+'.png?token=TOKEN_TEST';
  await new Promise(r=>setTimeout(r,10));
}
const log=lines.join('\n');
assert.match(log,/JS_IMAGE_LOAD_FAILED/); assert.match(log,/JS_MEDIA_LOAD_FAILED/);
assert.doesNotMatch(log,/USER_TEST|PASS_TEST|TOKEN_TEST/);
const {displayUrl}=await import('../src/Engine.Js/js/network.js');
for(const x of ['file:///font.ttf?TOKEN_TEST','https://USER_TEST@example.invalid/font.ttf?TOKEN_TEST','./font.ttf?TOKEN_TEST']){
  assert.match(displayUrl(x),/font\.ttf$/); assert.doesNotMatch(displayUrl(x),/_TEST/);
}
console.log('JS_URL PASS');