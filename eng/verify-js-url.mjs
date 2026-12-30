import assert from 'node:assert/strict';
const lines=[];
console.error=console.warn=(...a)=>lines.push(a.join(' '));
globalThis.fetch=async req=>new Response('bad bytes',{status:req.url.includes('decode')?200:404});
globalThis.__media={make:()=>1,load(){throw Error('codec error https://USER_TEST@example.invalid/hidden?TOKEN_TEST')}};
globalThis.__host={fontAdd:()=> 'INVALID: bad bytes'};
const {page}=await import('../src/Engine.Js/js/page.js');
page({html:'',url:'http://localhost/',width:64,height:64});
for(const name of ['img','video','audio']){
  for(const origin of ['USER_TEST:PASS_TEST@example.invalid','example.invalid/missing','example.invalid/decode']){
    const el=document.createElement(name);
    el.src='https://'+origin+'/'+name+'.png?token=TOKEN_TEST';
    await new Promise(r=>setTimeout(r,10));
  }
}
await new FontFace('Review','url("https://example.invalid/decode/font.ttf?TOKEN_TEST")').load().catch(()=>{});
const log=lines.join('\n');
assert.match(log,/JS_FETCH_NOT_FOUND .*missing\/img.png/);
assert.match(log,/JS_FONT_INVALID.*font.ttf/);
assert.match(log,/JS_IMAGE_LOAD_FAILED: .*decode\/img.png/);
assert.match(log,/JS_MEDIA_LOAD_FAILED: .*decode\/video.png: codec error/);
assert.match(log,/JS_IMAGE_LOAD_FAILED/); assert.match(log,/JS_MEDIA_LOAD_FAILED/);
assert.doesNotMatch(log,/USER_TEST|PASS_TEST|TOKEN_TEST/);
const {displayUrl}=await import('../src/Engine.Js/js/network.js');
for(const x of ['file:///font.ttf?TOKEN_TEST','https://USER_TEST@example.invalid/font.ttf?TOKEN_TEST','./font.ttf?TOKEN_TEST']){
  assert.match(displayUrl(x),/font\.ttf$/); assert.doesNotMatch(displayUrl(x),/_TEST/);
}
console.log('JS_URL PASS');