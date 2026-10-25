const fs=require('node:fs'),path=require('node:path'),assert=require('node:assert/strict'),crypto=require('node:crypto');
(async()=>{
  const [product,name,core,output]=process.argv.slice(2),m=await require(path.resolve(product,name+'.js'))();
  const p=m._host_verify();assert(p,'compiled WASM host checks');let raw;
  try{raw=m.UTF8ToString(p);}finally{m._host_free(p);}
  assert.equal(raw,fs.readFileSync(core,'utf8'),'portable state/save/PCM bytes');
  const sp=m._host_scene_verify();assert(sp,'compiled WASM alpha checks');const sceneRaw=m.UTF8ToString(sp),scene=JSON.parse(sceneRaw),expected=JSON.parse(fs.readFileSync(core+'.scene.json','utf8'));
  assert.equal(scene.status,'passed');assert.equal(scene.checks.length,34);
  for(const item of [scene,expected])assert.equal(crypto.createHash('sha256').update(item.packet.sceneCanonicalJson).digest('hex'),item.packet.sceneSha256);
  let maxDifference=0;
  function compare(a,b,key='root'){
    if(typeof a==='number'&&typeof b==='number'){const d=Math.abs(a-b);maxDifference=Math.max(maxDifference,d);assert(d<=3e-5+Math.max(Math.abs(a),Math.abs(b))*3e-6,key);return;}
    if(a&&b&&typeof a==='object'&&typeof b==='object'){assert.deepEqual(Object.keys(a),Object.keys(b),key);for(const k of Object.keys(a)){if(k==='sceneSha256')continue;if(k==='sceneCanonicalJson'){compare(JSON.parse(a[k]),JSON.parse(b[k]),key+'.canonical');continue;}compare(a[k],b[k],key+'.'+k);}return;}
    assert.deepEqual(a,b,key);
  }
  compare(scene,expected);fs.mkdirSync(output,{recursive:true});fs.writeFileSync(path.join(output,'verification.json'),raw);fs.writeFileSync(path.join(output,'scene-verification.json'),sceneRaw);
  fs.writeFileSync(path.join(output,'report.json'),JSON.stringify({status:'passed',runtime:'actual LLVM WASM',hostChecks:JSON.parse(raw).checks.length,sceneChecks:34,maximumSceneDifference:maxDifference,portableBytesEqual:true},null,2));
  console.log('actual WASM: 31 host / 34 authored alpha radiance checks passed');
})().catch(e=>{console.error(e);process.exitCode=1;});
