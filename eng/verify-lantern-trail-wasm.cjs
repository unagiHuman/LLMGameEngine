const fs=require('node:fs'),path=require('node:path'),assert=require('node:assert/strict');
(async()=>{
 const [runtime,reference,output]=process.argv.slice(2),ref=JSON.parse(fs.readFileSync(reference,'utf8'));
 const m=await require(path.resolve(runtime,'Samples.LanternTrail.Browser.js'))();
 function text(name,value){const b=new TextEncoder().encode(value),p=m._trail_alloc(b.length+1);assert(p);m.HEAPU8.set(b,p);try{return m[name](p,b.length);}finally{m._trail_free(p);}}
 const query=name=>m.UTF8ToString(m[name]());
 assert.equal(text('_trail_init',JSON.stringify({gameId:ref.gameId??'lantern-trail',sourceHash:ref.sourceHash})),1,query('_trail_error'));
 assert.deepEqual(JSON.parse(query('_trail_state')),JSON.parse(ref.initial));assert.equal(query('_trail_save'),ref.initialSave);
 const initialFrames=JSON.parse(query('_trail_frame'));assert(initialFrames.length<=4);assert(initialFrames.every(f=>f.instances.length<=32));
 for(const action of ref.actions??[])assert.equal(text('_trail_pointer_tick',JSON.stringify({aim:action.aim,primary:action.primary?{sequence:action.primary.sequence,aim:action.primary.target}:null})),1,query('_trail_error'));
 for(const input of ref.trace)assert.equal(m._trail_tick(input.x,input.z,+input.dash),1,query('_trail_error'));
 assert.deepEqual(JSON.parse(query('_trail_state')),JSON.parse(ref.final));assert.equal(query('_trail_save'),ref.save);
 let lifeCheckpoints=0;
 if(ref.lifeTrace?.length){
  assert.equal(text('_trail_restore',ref.initialSave),1);
  for(let tick=0;tick<=1040;tick++){
   if(tick>0){const aim=tick===400?{x:1400,y:-350,z:-650}:{x:0,y:-350,z:0};assert.equal(text('_trail_pointer_tick',JSON.stringify({aim,primary:tick===400?{sequence:1,aim}:null})),1,query('_trail_error'));}
   const expected=ref.lifeTrace.find(x=>x.tick===tick);if(expected){assert.deepEqual(JSON.parse(query('_trail_state')),expected.state);assert.equal(query('_trail_save'),expected.save);lifeCheckpoints++;}
  }
  assert.equal(text('_trail_restore',ref.save),1);
 }
 let trialConditions=0;
 for(const trial of ref.trialTrace??[]){
  assert.equal(text('_trail_init',JSON.stringify({gameId:ref.gameId,sourceHash:ref.sourceHash})),1);
  assert.equal(text('_trail_command',JSON.stringify({action:'trial',payload:JSON.parse(trial.config)})),1,query('_trail_error'));
  assert.deepEqual(JSON.parse(query('_trail_state')),JSON.parse(trial.initial));assert.equal(query('_trail_save'),trial.initialSave);
  for(const action of ref.actions)assert.equal(text('_trail_pointer_tick',JSON.stringify({aim:action.aim,primary:action.primary?{sequence:action.primary.sequence,aim:action.primary.target}:null})),1,query('_trail_error'));
  assert.deepEqual(JSON.parse(query('_trail_state')),JSON.parse(trial.final));assert.equal(query('_trail_save'),trial.save);
  assert.equal(text('_trail_command',JSON.stringify({action:'notes',payload:JSON.parse(trial.notes)})),1);
  assert.equal(text('_trail_command',JSON.stringify({action:'next-layout'})),1);
  assert.deepEqual(JSON.parse(query('_trail_state')),JSON.parse(trial.next));assert.equal(query('_trail_save'),trial.nextSave);
  assert.equal(text('_trail_command',JSON.stringify({action:'trial',payload:{profile:'invalid',layout:0}})),0);
  assert.equal(query('_trail_save'),trial.nextSave);trialConditions++;
 }
 assert.equal(text('_trail_restore',ref.save),1);
 const held=query('_trail_save');assert.equal(text('_trail_restore','corrupt-save'),0);assert.equal(query('_trail_save'),held);
 assert.equal(m._trail_tick(9,0,0),0);assert.equal(query('_trail_save'),held);
 assert.equal(text('_trail_restore',ref.initialSave),1);assert.deepEqual(JSON.parse(query('_trail_state')),JSON.parse(ref.initial));
 assert.equal(m._trail_look(1),1);assert(JSON.parse(query('_trail_frame')).length>0);
 let screenDirections=0;
 if(!ref.usesPointer)for(const close of [0,1])for(const [right,up] of [[1,0],[-1,0],[0,1],[0,-1]]){
  assert.equal(text('_trail_restore',ref.initialSave),1);assert.equal(m._trail_camera(close),1);
  const a=JSON.parse(query('_trail_state')),matrix=JSON.parse(query('_trail_frame'))[0].uniform;
  assert.equal(m._trail_controls(right,up,0),1);const b=JSON.parse(query('_trail_state'));
  const dx=b.x-a.x,dz=b.z-a.z;
  assert(right?dx*right>0:dx===0);assert(up?dz*up>0:dz===0);screenDirections++;
 }
 assert.equal(m._trail_dispose(),1);
 fs.mkdirSync(path.dirname(output),{recursive:true});fs.writeFileSync(output,JSON.stringify({status:'passed',gameId:ref.gameId,gameAxisDirections:screenDirections,actionSteps:ref.actions?.length??0,runtime:'NativeAOT-LLVM',traceSteps:ref.trace.length,exactStateAndSave:true,lifeCheckpoints,trialConditions,invalidSaveHeld:true,invalidInputHeld:true,initialPages:initialFrames.length,initialInstances:initialFrames.reduce((n,p)=>n+p.instances.length,0),sourceHash:ref.sourceHash},null,2));
 console.log('Same C# game: WASM/CoreCLR exact state and Save passed');
})().catch(e=>{console.error(e);process.exitCode=1;});
