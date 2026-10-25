// Requires a compiled NativeAOT-LLVM render-game module. SDK fixture bytes are never accepted.
const fs=require('node:fs'),path=require('node:path'),assert=require('node:assert/strict'),crypto=require('node:crypto');
const options=new Map();for(let i=2;i<process.argv.length;i+=2){if(!process.argv[i+1]||options.has(process.argv[i]))throw new Error('Invalid arguments');options.set(process.argv[i],process.argv[i+1]);}
if(options.size!==3||!options.get('--runtime')||!options.get('--expected')||!options.get('--output'))throw new Error('Use --runtime <real-native-module-directory> --expected <CoreCLR-probe-directory> --output <new-directory>');
const runtime=path.resolve(options.get('--runtime')),expected=path.resolve(options.get('--expected')),output=path.resolve(options.get('--output'));
if(fs.existsSync(output))throw new Error('Use a new output directory');fs.mkdirSync(output,{recursive:true});
const hash=bytes=>crypto.createHash('sha256').update(bytes).digest('hex');
const report={schemaVersion:1,status:'failed',runtime:'NativeAOT-LLVM',scope:'Actual WASM C ABI execution and first proposal equality against the CoreCLR render-game probe; no Browser/GPU',checks:[]};
function check(name,condition){report.checks.push({name,passed:!!condition});assert(condition,name);}
async function run(){
 const wasmPath=path.join(runtime,'Engine.Gameplay.Browser.wasm'),jsPath=path.join(runtime,'Engine.Gameplay.Browser.js');
 const wasm=fs.readFileSync(wasmPath),js=fs.readFileSync(jsPath);
 check('real-runtime-artifacts-required',wasm.length>8&&wasm.subarray(0,8).equals(Buffer.from([0,97,115,109,1,0,0,0]))&&!js.includes(Buffer.from('SDK_RUNTIME_FIXTURE_NOT_NATIVEAOT')));
 const baseline=JSON.parse(fs.readFileSync(path.join(expected,'coreclr.json'),'utf8'));
 check('passed-coreclr-render-game-baseline',baseline.runtime==='CoreCLR'&&baseline.status==='passed'&&baseline.failed===0&&baseline.checks===18&&baseline.templateProposal?.schemaVersion===1);
 const input=JSON.parse(fs.readFileSync(path.join(expected,'input.json'),'utf8'));
 const factory=require(jsPath);assert.equal(typeof factory,'function','Native module must export its Emscripten factory');
 const m=await factory({locateFile:name=>path.join(runtime,name)});
 const symbols=['_engine_alloc','_engine_free','_engine_render_init','_engine_render_prepare','_engine_render_proposal','_engine_render_sequence','_engine_render_commit','_engine_render_discard','_engine_render_state','_engine_render_error','_engine_render_dispose'];
 check('actual-wasm-exports-present',m.HEAPU8 instanceof Uint8Array&&typeof m.UTF8ToString==='function'&&symbols.every(name=>typeof m[name]==='function'));
 const text=pointer=>{assert(pointer>0,'Missing native text pointer');return m.UTF8ToString(pointer);};
 const error=()=>text(m._engine_render_error());
 const ok=result=>assert.equal(result,1,error());
 function prepare(value){const bytes=new TextEncoder().encode(JSON.stringify(value)),pointer=m._engine_alloc(bytes.length+1);assert(pointer>0,'Native allocation failed');
  try{m.HEAPU8.set(bytes,pointer);ok(m._engine_render_prepare(pointer,bytes.length));}finally{m._engine_free(pointer);}}
 const state=()=>text(m._engine_render_state());
 ok(m._engine_render_init());check('initial-state-before-update',state()==='0');
 prepare(input);const firstSequence=m._engine_render_sequence(),pointer=m._engine_render_proposal(),firstJson=text(pointer),first=JSON.parse(firstJson);
 assert.deepEqual(first,baseline.templateProposal);check('actual-wasm-first-proposal-equals-coreclr',firstSequence===first.sequence&&state()==='0'&&first.tick===1&&first.timeSeconds===input.deltaSeconds);
 check('pending-dispose-and-reinit-rejected',m._engine_render_dispose()===0&&error()==='BROWSER_RENDER_PENDING'&&m._engine_render_init()===0&&error()==='BROWSER_RENDER_PENDING');
 const oldProposal=text(pointer);check('state-error-text-do-not-invalidate-proposal',oldProposal===firstJson&&m._engine_render_proposal()===pointer);
 check('wrong-sequence-keeps-pending-state',m._engine_render_commit(firstSequence+1)===0&&state()==='0'&&m._engine_render_sequence()===firstSequence);
 ok(m._engine_render_commit(firstSequence));check('commit-adopts-state-without-another-update',state()===first.state&&m._engine_render_sequence()===0&&m._engine_render_proposal()===0);
 prepare(input);const discarded=JSON.parse(text(m._engine_render_proposal()));ok(m._engine_render_discard(discarded.sequence));
 prepare(input);const retried=JSON.parse(text(m._engine_render_proposal()));
 check('discard-retry-keeps-accepted-clock-and-state',state()===first.state&&retried.sequence>discarded.sequence&&retried.tick===discarded.tick&&retried.tick===2
  &&retried.timeSeconds===discarded.timeSeconds&&retried.timeSeconds===2*input.deltaSeconds&&retried.state===discarded.state);
 check('discarded-sequence-cannot-commit-retry',m._engine_render_commit(discarded.sequence)===0&&state()===first.state&&m._engine_render_sequence()===retried.sequence);
 ok(m._engine_render_discard(retried.sequence));
 const malformed=m._engine_alloc(1);assert(malformed>0);try{m.HEAPU8[malformed]=0xff;check('invalid-utf8-input-preserves-state',m._engine_render_prepare(malformed,1)===0&&error()==='BROWSER_RENDER_INPUT_UTF8'&&state()===first.state&&m._engine_render_sequence()===0);}finally{m._engine_free(malformed);}
 check('allocation-range-and-free',m._engine_alloc(0)===0&&m._engine_alloc(1048578)===0);
 ok(m._engine_render_dispose());ok(m._engine_render_init());check('dispose-and-new-factory-reset',state()==='0'&&m._engine_render_sequence()===0);ok(m._engine_render_dispose());
 report.artifacts={wasm:{path:wasmPath,bytes:wasm.length,sha256:hash(wasm)},js:{path:jsPath,bytes:js.length,sha256:hash(js)},expected:path.join(expected,'coreclr.json')};
 report.sameFirstProposalAsCoreClr=true;report.status='passed';
}
run().catch(error=>{report.error=error.stack||String(error);process.exitCode=1;}).finally(()=>{
 report.checkCount=report.checks.length;report.failed=report.checks.filter(c=>!c.passed).length;
 fs.writeFileSync(path.join(output,'nativeaot-render-wasm.json'),JSON.stringify(report,null,2)+'\n');console.log(`NativeAOT render-game ${report.status}: ${report.checks.filter(c=>c.passed).length}/${report.checks.length}`);
});
