const fs=require('node:fs'),path=require('node:path'),assert=require('node:assert/strict');
(async()=>{
  const [runtime,name,core,output]=process.argv.slice(2),m=await require(path.resolve(runtime,name+'.js'))();
  const p=m._host_verify();assert(p,'WASM C# self-test failed');let result,raw;
  try{raw=m.UTF8ToString(p);result=JSON.parse(raw);}finally{m._host_free(p);}
  assert.equal(raw,fs.readFileSync(core,'utf8'),'portable CoreCLR/WASM state/checkpoint/PCM JSON bytes differ');
  const sp=m._host_scene_verify();assert(sp,'WASM Scene C# checks failed');
  const sceneRaw=m.UTF8ToString(sp),scene=JSON.parse(sceneRaw),expected=JSON.parse(fs.readFileSync(core+'.scene.json','utf8'));
  assert.equal(scene.status,'passed');assert.equal(scene.checks.length,132);
  for(const item of [scene,expected])assert.equal(require('node:crypto').createHash('sha256').update(item.packet.sceneCanonicalJson).digest('hex'),item.packet.sceneSha256);
  let maximumAbsoluteDifference=0;const owners=new Map(),reverseOwners=new Map();
  function compare(a,b,key='root'){
    if(typeof a==='number'&&typeof b==='number'){const delta=Math.abs(a-b);maximumAbsoluteDifference=Math.max(maximumAbsoluteDifference,delta);assert(delta<=0.00003+Math.max(Math.abs(a),Math.abs(b))*0.000003,key+': numeric mismatch '+a+' / '+b);return;}
    if(a&&b&&typeof a==='object'&&typeof b==='object'){assert.deepEqual(Object.keys(a),Object.keys(b),key);for(const k of Object.keys(a)){if(k==='sceneSha256')continue;if(k==='sceneCanonicalJson'){compare(JSON.parse(a[k]),JSON.parse(b[k]),key+'.canonical');continue;}compare(a[k],b[k],key+'.'+k);}return;}
    if(key.endsWith('.motionIdentity')){const re=/^([a-f0-9]{32}):([0-9]+)$/,x=re.exec(a),y=re.exec(b);assert(x&&y,key);assert.equal(x[2],y[2],key);if(owners.has(x[1]))assert.equal(owners.get(x[1]),y[1],key);if(reverseOwners.has(y[1]))assert.equal(reverseOwners.get(y[1]),x[1],key);owners.set(x[1],y[1]);reverseOwners.set(y[1],x[1]);return;}
    assert.deepEqual(a,b,key);
  }
  compare(scene,expected);fs.mkdirSync(output,{recursive:true});fs.writeFileSync(path.join(output,'scene-verification.json'),sceneRaw);fs.writeFileSync(path.join(output,'scene-comparison.json'),JSON.stringify({status:'passed',checks:132,maximumAbsoluteDifference,scope:'Independent real WASM SceneGraph / mesh / material / camera / LOD history; original hashes validated; random Builder owner GUIDs compared with bijective renaming and exact generation suffix, float values compared at 3e-5 absolute + 3e-6 relative.'},null,2));
  const {WasmGameHost}=await import(require('node:url').pathToFileURL(path.resolve(__dirname,'../../web/browser-host/game-host.mjs')).href);
  const host=new WasmGameHost(m),packet={timestamp:0,width:1320,height:720,active:true,paused:false,controls:[],pointers:[]};
  const readLights=()=>JSON.parse(m.UTF8ToString(m._host_scene_lights())),originalLights=readLights();
  const setBasis=value=>{const bytes=new TextEncoder().encode(JSON.stringify(value)),p=m._host_alloc(bytes.length);assert(p);try{m.HEAPU8.set(bytes,p);return m._host_scene_light_basis(p,bytes.length);}finally{m._host_free(p);}};
  const changed=structuredClone(originalLights);changed.lights.find(l=>l.id==='fill').position=[5,4,3];changed.lights.find(l=>l.id==='sun').linearColor=[.7,.8,1];
  assert.equal(setBasis(changed),1);const acceptedLights=readLights();assert.deepEqual(acceptedLights.lights.find(l=>l.id==='fill').position,[5,4,3]);
  const badBasis=structuredClone(changed);badBasis.lights[0].intensity=-1;assert.equal(setBasis(badBasis),0);assert.deepEqual(readLights(),acceptedLights);assert.equal(setBasis(originalLights),1);
  host.advance(packet);host.advance({...packet,timestamp:1000,controls:[{source:0,control:'Space',value:1}]});
  const state=host.advance({...packet,timestamp:50000});assert.equal(state.shots,1);assert.equal(state.tick,3);
  const save=host.save();host.advance({...packet,timestamp:100000});host.restore(save,110000);assert.equal(host.state().tick,3);
  const held=host.save();assert.throws(()=>host.restore('AAAA',110000));assert.equal(host.save(),held);
  assert.throws(()=>host.advance({...packet,timestamp:110001,controls:[{source:0,control:'Space',value:0},{source:0,control:'KeyD',value:2}]}));assert.equal(host.save(),held);
  assert.equal(host.pcm(1024).length,2048);host.dispose();host.dispose();assert.throws(()=>host.state());
  fs.mkdirSync(output,{recursive:true});fs.writeFileSync(path.join(output,'verification.json'),raw);
  fs.writeFileSync(path.join(output,'report.json'),JSON.stringify({status:'passed',runtime:'NativeAOT-LLVM browser-wasm / Node',checks:result.checks.length,coreEquality:true,cAbiLifecycle:true,lightBasisAbi:true,saveFailureHeld:true,pcm:true},null,2));
  console.log('Actual WASM host / C ABI / CoreCLR state + save + PCM equality passed: '+result.checks.length+' portable checks');
})().catch(e=>{console.error(e);process.exitCode=1;});
