// Verify the actual NativeAOT WASM exports, without using a managed interpreter.
const fs=require('node:fs'), path=require('node:path'), assert=require('node:assert/strict');
async function run(){
 const [runtime, content, expected, output]=process.argv.slice(2);
 const m=await require(path.resolve(runtime,'Engine.Gameplay.Browser.js'))();
 const report=JSON.parse(fs.readFileSync(path.join(expected,'coreclr.json'),'utf8'));
 const enc=new TextEncoder();
 function textCall(name,text,...rest){const b=enc.encode(text),p=m._engine_alloc(b.length+1);assert(p);m.HEAPU8.set(b,p);try{return m[name](p,b.length,...rest);}finally{m._engine_free(p);}}
 const prefab=fs.readFileSync(path.join(content,'gravity-gate-prefab.json'),'utf8');
 const hash=report.save.state.assetManifestSha256;
 const bytes=enc.encode(hash),h=m._engine_alloc(bytes.length+1);m.HEAPU8.set(bytes,h);
 assert.equal(textCall('_engine_init',prefab,h,bytes.length),1,m.UTF8ToString(m._engine_error()));m._engine_free(h);
 assert.equal(textCall('_engine_action','start',0),1);
 for(let i=1;i<=60;i++)assert.equal(m._engine_tick(1,i===48?1:0),1,m.UTF8ToString(m._engine_error()));
 assert.deepEqual(JSON.parse(m.UTF8ToString(m._engine_state())),report.before);
 const save=m.UTF8ToString(m._engine_save());
 assert.deepEqual(JSON.parse(save),report.save);
 for(let i=0;i<20;i++)assert.equal(m._engine_tick(1,0),1);
 assert.deepEqual(JSON.parse(m.UTF8ToString(m._engine_state())),report.after);
 assert.equal(textCall('_engine_restore',save),1);
 assert.deepEqual(JSON.parse(m.UTF8ToString(m._engine_state())),report.before);
 for(let i=0;i<20;i++)assert.equal(m._engine_tick(1,0),1);
 assert.deepEqual(JSON.parse(m.UTF8ToString(m._engine_state())),report.after);
 const held=m.UTF8ToString(m._engine_state());
 assert.equal(textCall('_engine_restore',save.replace('"schemaVersion":2','"schemaVersion":99')),0);
 assert.equal(m.UTF8ToString(m._engine_state()),held);
 assert.equal(textCall('_engine_action','reset',0),1);assert.equal(textCall('_engine_action','start',0),1);assert.equal(m._engine_tick(-1,1),1,m.UTF8ToString(m._engine_error()));
 assert.equal(JSON.parse(m.UTF8ToString(m._engine_state())).tick,1);
 const resetSave=m.UTF8ToString(m._engine_save()),resetState=m.UTF8ToString(m._engine_state());assert.equal(m._engine_tick(0,0),1);assert.equal(textCall('_engine_restore',resetSave),1);assert.equal(m.UTF8ToString(m._engine_state()),resetState);
 assert(m._engine_frame()>0);assert.equal(m._engine_dispose(),1);assert.equal(m._engine_frame(),0);
 fs.mkdirSync(output,{recursive:true});fs.writeFileSync(path.join(output,'nativeaot-wasm.json'),JSON.stringify({runtime:'NativeAOT-LLVM',status:'passed',sameStateAndSaveAsCoreClr:true,invalidSaveHeld:true,resetAfterRecording:true,disposed:true},null,2));
 console.log('NativeAOT WASM game / JSON / C ABI / restore / CoreCLR equality passed');
}
run().catch(e=>{console.error(e);process.exitCode=1;});
