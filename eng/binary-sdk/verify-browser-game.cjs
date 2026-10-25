const fs=require('node:fs'),path=require('node:path'),assert=require('node:assert/strict');
(async()=>{
  const [runtime,name,core,output]=process.argv.slice(2),m=await require(path.resolve(runtime,name+'.js'))();
  const p=m._host_verify();assert(p,'WASM C# self-test failed');let result,raw;
  try{raw=m.UTF8ToString(p);result=JSON.parse(raw);}finally{m._host_free(p);}
  assert.equal(raw,fs.readFileSync(core,'utf8'),'portable CoreCLR/WASM state/checkpoint/PCM JSON bytes differ');
  const {WasmGameHost}=await import(require('node:url').pathToFileURL(path.resolve(__dirname,'../../web/browser-host/game-host.mjs')).href);
  const host=new WasmGameHost(m),packet={timestamp:0,width:1280,height:720,active:true,paused:false,controls:[],pointers:[]};
  host.advance(packet);host.advance({...packet,timestamp:1000,controls:[{source:0,control:'Space',value:1}]});
  const state=host.advance({...packet,timestamp:50000});assert.equal(state.shots,1);assert.equal(state.tick,3);
  const save=host.save();host.advance({...packet,timestamp:100000});host.restore(save,110000);assert.equal(host.state().tick,3);
  const held=host.save();assert.throws(()=>host.restore('AAAA',110000));assert.equal(host.save(),held);
  assert.throws(()=>host.advance({...packet,timestamp:110001,controls:[{source:0,control:'Space',value:0},{source:0,control:'KeyD',value:2}]}));assert.equal(host.save(),held);
  assert.equal(host.pcm(1024).length,2048);host.dispose();host.dispose();assert.throws(()=>host.state());
  fs.mkdirSync(output,{recursive:true});fs.writeFileSync(path.join(output,'verification.json'),raw);
  fs.writeFileSync(path.join(output,'report.json'),JSON.stringify({status:'passed',runtime:'NativeAOT-LLVM browser-wasm / Node',checks:result.checks.length,coreEquality:true,cAbiLifecycle:true,saveFailureHeld:true,pcm:true},null,2));
  console.log('Actual WASM host / C ABI / CoreCLR state + save + PCM equality passed: '+result.checks.length+' portable checks');
})().catch(e=>{console.error(e);process.exitCode=1;});
