const fs=require('node:fs'),path=require('node:path'),assert=require('node:assert/strict');
(async()=>{
  const [oldProduct,newProduct,sdk,output]=process.argv.slice(2),name='SurfaceGame';
  const {WasmGameHost}=await import(require('node:url').pathToFileURL(path.resolve(sdk,'web/browser-host/game-host.mjs')).href);
  const beforeModule=await require(path.resolve(oldProduct,name+'.js'))(),before=new WasmGameHost(beforeModule);
  const packet={timestamp:0,width:1280,height:720,active:true,paused:false,controls:[],pointers:[]};
  before.advance(packet);before.advance({...packet,timestamp:50000,controls:[{source:0,control:'Space',value:1}]});
  assert.equal(beforeModule._host_restore_view(7,5,9,-.7,-.2),1);const state=before.state(),saved=before.save(),oldPlan=beforeModule.UTF8ToString(beforeModule._host_scene_plan());before.dispose();
  const afterModule=await require(path.resolve(newProduct,name+'.js'))(),after=new WasmGameHost(afterModule);
  after.restore(saved,0);assert.equal(afterModule._host_restore_view(...state.eye,state.yaw,state.pitch),1);
  assert.equal(after.save(),saved);for(const key of ['tick','shots','positionRaw','eye','yaw','pitch'])assert.deepEqual(after.state()[key],state[key],key);
  assert.equal(afterModule._host_restore_view(NaN,0,0,0,0),0);assert.deepEqual(after.state().eye,state.eye);assert.equal(after.save(),saved);
  assert.notEqual(fs.readFileSync(path.join(oldProduct,name+'.wasm')).toString('base64'),fs.readFileSync(path.join(newProduct,name+'.wasm')).toString('base64'));
  const newPlan=afterModule.UTF8ToString(afterModule._host_scene_plan());assert.notEqual(newPlan,oldPlan);const plan=JSON.parse(newPlan);assert(plan.materialPrograms.length>0);after.dispose();
  fs.writeFileSync(output,JSON.stringify({status:'passed',actualModules:2,checkpointBytes:Buffer.from(saved,'base64').length,tick:state.tick,shots:state.shots,eye:state.eye,yaw:state.yaw,pitch:state.pitch,invalidViewHeld:true,scope:'Two independently rebuilt real LLVM WASM modules; explicit checkpoint and camera restoration, no method hot swap.'},null,2));
})().catch(e=>{console.error(e);process.exitCode=1;});
