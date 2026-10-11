// SDK boundary checks using real managed DLLs and cooked rendering; native runtime bytes are fixtures.
import fs from 'node:fs';
import path from 'node:path';
import {fileURLToPath} from 'node:url';
import {createHash} from 'node:crypto';
import {spawnSync} from 'node:child_process';
import assert from 'node:assert/strict';

const options=new Map();
for(let i=2;i<process.argv.length;i+=2){if(!process.argv[i+1]||options.has(process.argv[i]))throw new Error('Invalid arguments');options.set(process.argv[i],process.argv[i+1]);}
if(options.size!==3||!options.get('--site')||!options.get('--il')||!options.get('--output'))throw new Error('Use --site <common-publication> --il <managed-bin-or-lib> --output <new-directory>');
const repository=path.resolve(path.dirname(fileURLToPath(import.meta.url)),'..');
const site=fs.realpathSync(options.get('--site')),il=fs.realpathSync(options.get('--il')),output=path.resolve(options.get('--output'));
if(fs.existsSync(output))throw new Error('Use a new output directory');
const inside=(a,b)=>{const relative=path.relative(a,b);return !relative||relative!=='..'&&!relative.startsWith('..'+path.sep)&&!path.isAbsolute(relative);};
if([site,il].some(input=>inside(input,output)||inside(output,input)))throw new Error('Output overlaps inputs');
for(let ancestor=path.dirname(output);;ancestor=path.dirname(ancestor)){if(fs.existsSync(ancestor)&&fs.lstatSync(ancestor).isSymbolicLink())throw new Error('Output has a redirected ancestor');if(path.dirname(ancestor)===ancestor)break;}
fs.mkdirSync(output,{recursive:true});
const hash=bytes=>createHash('sha256').update(bytes).digest('hex'),readJson=file=>JSON.parse(fs.readFileSync(file,'utf8'));
const checks=[],commands=[],report={schemaVersion:1,status:'failed',scope:'SDK scaffolding/inventory/assembly and MSBuild item evaluation; no compile, restore, NativeAOT or GPU execution',
  nativeRuntime:{kind:'explicit fixture bytes',executed:false,nativeAotVerified:false},checks};
const check=(name,passed,detail)=>{checks.push({name,passed,detail});if(!passed)throw new Error(name);};
const sdk=path.join(output,'fixture-sdk'),game=path.join(output,'Game'),native=path.join(output,'fixture-native');
function copy(from,to){fs.mkdirSync(path.dirname(to),{recursive:true});fs.cpSync(from,to,{recursive:true,errorOnExist:true,force:false});}
function write(file,value){fs.mkdirSync(path.dirname(file),{recursive:true});fs.writeFileSync(file,value);}
function files(root,relative=''){
  return fs.readdirSync(path.join(root,relative),{withFileTypes:true}).flatMap(entry=>{
    const name=relative?relative+'/'+entry.name:entry.name;
    if(entry.isSymbolicLink())throw new Error('Verifier input has a symlink');
    return entry.isDirectory()?files(root,name):[name];
  }).sort();
}
function inventory(root,profile){
  const payload=files(root).filter(name=>!name.startsWith('sources/')&&name!=='browser-sdk.json').map(name=>{
    const bytes=fs.readFileSync(path.join(root,name));return{path:name,bytes:bytes.length,sha256:hash(bytes)};
  });
  const manifest={schemaVersion:1,profile,runtime:'NativeAOT-LLVM',sdkVersion:'10.0.401',experimental:true,
    verificationFixture:true,nativeRuntimeAvailable:false,files:payload};
  write(path.join(root,'browser-sdk.json'),JSON.stringify(manifest,null,2)+'\n');return hash(fs.readFileSync(path.join(root,'browser-sdk.json')));
}
function command(operation,args,expected=null){
  const result=spawnSync(process.execPath,[path.join(sdk,'tools/sdk.cjs'),operation,...args],{encoding:'utf8',maxBuffer:8*1024*1024});
  if(result.error)throw result.error;
  const record={operation,args,status:result.status,stdout:result.stdout,stderr:result.stderr};commands.push(record);
  if(expected)assert(result.status!==0&&result.stderr.includes(expected),JSON.stringify(record));
  else assert.equal(result.status,0,JSON.stringify(record));
  return record;
}
function replaceTemporarily(file,bytes,action){const original=fs.readFileSync(file);try{fs.writeFileSync(file,bytes);action();}finally{fs.writeFileSync(file,original);}}
function changeBinding(patch,action){const file=path.join(game,'browser-game.json'),binding=readJson(file);replaceTemporarily(file,JSON.stringify({...binding,...patch}),action);}
function verifyPayload(publication){
  const payload=readJson(path.join(publication,'webgpu-payload.json'));
  assert.deepEqual(payload.map(p=>p.path).sort(),files(publication).filter(name=>name!=='webgpu-payload.json'));
  for(const p of payload){const bytes=fs.readFileSync(path.join(publication,p.path));assert.equal(bytes.length,p.bytes);assert.equal(hash(bytes),p.sha256);}
}

try{
  const manifest=readJson(path.join(site,'plan/authoring.manifest.json')),scene=readJson(path.join(site,'scene.json'));
  check('real-cooked-publication-profile',manifest.profile==='render-authoring-webgpu-v1'&&/^[a-f0-9]{64}$/.test(manifest.planSha256)
    &&[2,3,4,5,6].includes(scene.schemaVersion)&&/^[a-f0-9]{64}$/.test(scene.sceneSha256));
  report.inputs={site,il,planSha256:manifest.planSha256,sceneSha256:scene.sceneSha256,dlls:[]};
  for(const name of ['Engine.Core','Engine.Gameplay','Engine.Gameplay.Browser.Runtime']){
    const candidates=[path.join(il,name+'.dll'),path.join(il,name,'release',name+'.dll'),path.join(il,'bin',name,'release',name+'.dll')];
    const source=candidates.find(file=>fs.existsSync(file));if(!source)throw new Error('Managed DLL missing: '+name);
    const bytes=fs.readFileSync(source);assert(bytes.length>1024&&bytes[0]===0x4d&&bytes[1]===0x5a,'Expected a real PE managed assembly: '+name);
    copy(source,path.join(sdk,'lib',name+'.dll'));report.inputs.dlls.push({name,source,bytes:bytes.length,sha256:hash(bytes)});
  }
  check('real-three-engine-il-dlls',report.inputs.dlls.length===3);
  fs.mkdirSync(sdk,{recursive:true});copy(site,path.join(sdk,'web'));
  for(const name of ['Engine.Gameplay.Browser.js','Engine.Gameplay.Browser.wasm','webgpu-payload.json']){
    const file=path.join(sdk,'web',name);if(fs.existsSync(file))fs.unlinkSync(file);
  }
  const modules=fs.readdirSync(path.join(repository,'src/Engine.Rendering.WebGpu')).filter(name=>/^webgpu.*\.mjs$/.test(name)).sort();
  check('thirteen-current-executor-modules',modules.length===13&&modules.includes('webgpu-preparation.mjs')&&modules.every(name=>fs.readFileSync(path.join(site,name)).equals(fs.readFileSync(path.join(repository,'src/Engine.Rendering.WebGpu',name)))));
  for(const name of modules){fs.copyFileSync(path.join(repository,'src/Engine.Rendering.WebGpu',name),path.join(sdk,'web',name));}
  for(const [from,to] of [['render-game-host.mjs','render-game-host.mjs'],['render-game-main.mjs','main.mjs'],['render-game-index.html','index.html'],['render-game-startup-ui.mjs','startup-ui.mjs'],['render-game-startup-ui.css','startup-ui.css']]){
    fs.copyFileSync(path.join(repository,'eng/webgpu-sdk',from),path.join(sdk,'web',to));
  }
  copy(path.join(repository,'eng/webgpu-sdk/templates/render-game'),path.join(sdk,'templates/render-game'));
  for(const name of ['Directory.Build.props','Directory.Build.targets'])write(path.join(sdk,'templates/render-game',name),'<Project />\n');
  for(const [from,to] of [['eng/webgpu-sdk/sdk.cjs','tools/sdk.cjs'],['eng/private/webgpu-environment.ps1','tools/webgpu-environment.ps1'],
    ['eng/webgpu-sdk/Browser.props','build/Browser.props'],['eng/webgpu-sdk/new-game.ps1','new-game.ps1'],['eng/webgpu-sdk/build-game.ps1','build-game.ps1'],
    ['eng/webgpu-toolchain.json','webgpu-toolchain.json'],['global.json','global.json'],['LICENSE','LICENSE']])copy(path.join(repository,from),path.join(sdk,to));
  fs.mkdirSync(path.join(sdk,'packages')); // Empty by design: this verifier never restores the unavailable LLVM compiler.
  for(const name of ['BrowserRenderGame.cs','BrowserRenderContracts.cs'])copy(path.join(repository,'src/Engine.Gameplay.Browser.Runtime',name),path.join(sdk,'sources',name));
  write(path.join(sdk,'sources/InvalidReferenceOnly.cs'),'#error SDK reference sources must never compile\n');
  write(path.join(sdk,'web/sdk-assembly-fixture.json'),JSON.stringify({schemaVersion:1,nativeRuntime:'fixture bytes',nativeAotVerified:false}));
  const sdkHash=inventory(sdk,'render-game-webgpu-v1');report.sdkManifestSha256=sdkHash;
  command('new',[sdk,game]);command('validate',[game,sdk,sdkHash]);
  check('generic-new-and-bound-validate',readJson(path.join(game,'browser-game.json')).profile==='render-game-webgpu-v1'
    &&fs.readFileSync(path.join(game,'Game.cs')).equals(fs.readFileSync(path.join(repository,'eng/webgpu-sdk/templates/render-game/Game.cs')))
    &&JSON.stringify(readJson(path.join(game,'browser-render.json')))===JSON.stringify({schemaVersion:1,clocks:[]}));
  const rendered=path.join(game,'Rendering');
  check('generic-scaffold-owns-cooked-plan-scene',fs.readFileSync(path.join(rendered,'plan/authoring.manifest.json')).equals(fs.readFileSync(path.join(site,'plan/authoring.manifest.json')))
    &&fs.readFileSync(path.join(rendered,'scene.json')).equals(fs.readFileSync(path.join(site,'scene.json'))));
  write(path.join(game,'Content/InvalidDoNotCompile.cs'),'#error Content must never compile\n');
  write(path.join(game,'Rendering/InvalidDoNotCompile.cs'),'#error Rendering payload must never compile\n');
  const dotnet=process.env.DOTNET_HOST_PATH||process.env.DOTNET_ROOT&&path.join(process.env.DOTNET_ROOT,process.platform==='win32'?'dotnet.exe':'dotnet')||'dotnet';
  const evaluated=spawnSync(dotnet,['msbuild',path.join(game,'BrowserGame.csproj'),'-nologo','-getItem:Compile,Reference,ProjectReference'],
    {cwd:game,encoding:'utf8',maxBuffer:8*1024*1024,env:{...process.env,EMSDK_NODE:process.execPath,MSBuildEnableWorkloadResolver:'false',DOTNET_NOLOGO:'1'}});
  if(evaluated.error)throw evaluated.error;write(path.join(output,'compile-items.stdout.json'),evaluated.stdout);write(path.join(output,'compile-items.stderr.txt'),evaluated.stderr);
  assert.equal(evaluated.status,0,evaluated.stderr);const items=JSON.parse(evaluated.stdout).Items;
  const sdkLib=fs.realpathSync(path.join(sdk,'lib')),dllNames=['Engine.Core','Engine.Gameplay','Engine.Gameplay.Browser.Runtime'];
  const referencePath=value=>path.resolve(game,value.replaceAll('\\',path.sep).replaceAll('/',path.sep));
  const referenceDetails=items.Reference.map(item=>{
    const name=path.posix.basename(item.Identity.replaceAll('\\','/')).replace(/\.dll$/i,'');
    const paths=[item.HintPath,item.FullPath,...(/\.dll$/i.test(item.Identity)?[item.Identity]:[])].filter(Boolean).map(referencePath);
    const expected=path.join(sdkLib,name+'.dll');
    return {name,identity:item.Identity,hintPath:item.HintPath??null,fullPath:item.FullPath??null,paths,
      sdkDll:dllNames.includes(name)&&paths.length>0&&paths.every(file=>inside(sdkLib,file)&&fs.existsSync(file)&&fs.realpathSync(file)===expected)};
  });
  check('compile-excludes-content-rendering-sdk-sources',items.Compile.length===2
    &&items.Compile.map(item=>item.Identity.replaceAll('\\','/')).sort().join(',')==='BrowserExports.cs,Game.cs'
    &&items.ProjectReference.length===0);
  check('engine-dll-references-resolve-inside-sdk-lib',referenceDetails.length===dllNames.length
    &&referenceDetails.every(item=>item.sdkDll)&&dllNames.every(name=>referenceDetails.filter(item=>item.name===name).length===1),referenceDetails);
  report.msbuild={evaluatedOnly:true,compiled:false,restored:false,compileInputs:items.Compile.map(i=>i.Identity),projectReferenceCount:items.ProjectReference.length,references:referenceDetails};

  write(path.join(native,'Engine.Gameplay.Browser.js'),"// Deliberate SDK assembly fixture. This is not a NativeAOT runtime.\nthrow new Error('SDK_RUNTIME_FIXTURE_NOT_NATIVEAOT');\n");
  write(path.join(native,'Engine.Gameplay.Browser.wasm'),Buffer.from([0,97,115,109,1,0,0,0]));
  const assembled=path.join(output,'assembled-generic');command('assemble',[game,native,assembled]);verifyPayload(assembled);
  const profile=readJson(path.join(assembled,'webgpu-game.json'));
  check('generic-assemble-real-cook-and-exact-inventory',profile.profile==='render-game-webgpu-v1'&&profile.planSha256===manifest.planSha256&&profile.sceneSha256===scene.sceneSha256
    &&Array.isArray(profile.clocks)&&profile.clocks.length===0
    &&fs.readFileSync(path.join(assembled,'plan/authoring.manifest.json')).equals(fs.readFileSync(path.join(site,'plan/authoring.manifest.json')))
    &&modules.every(name=>fs.readFileSync(path.join(assembled,name)).equals(fs.readFileSync(path.join(repository,'src/Engine.Rendering.WebGpu',name))))
    &&!fs.existsSync(path.join(assembled,'InvalidDoNotCompile.cs')));
  check('assembly-native-fixture-explicitly-labelled',readJson(path.join(assembled,'sdk-assembly-fixture.json')).nativeAotVerified===false
    &&fs.readFileSync(path.join(assembled,'Engine.Gameplay.Browser.js'),'utf8').includes('SDK_RUNTIME_FIXTURE_NOT_NATIVEAOT'));
  const dll=path.join(sdk,'lib/Engine.Core.dll');
  replaceTemporarily(dll,Buffer.concat([fs.readFileSync(dll),Buffer.from([0])]),()=>command('validate',[game],'SDK_PAYLOAD lib/Engine.Core.dll'));
  check('tampered-dll-rejected',true);
  const dllBytes=fs.readFileSync(dll);try{fs.unlinkSync(dll);command('validate',[game],'ENOENT');}finally{fs.writeFileSync(dll,dllBytes);}check('missing-dll-rejected',true);
  const extra=path.join(sdk,'extra.bin');try{write(extra,'unexpected');command('validate',[game],'SDK_INVENTORY');}finally{fs.unlinkSync(extra);}check('extra-sdk-payload-rejected',true);
  changeBinding({sdkManifestSha256:'0'.repeat(64)},()=>command('validate',[game],'SDK_BINDING_HASH'));check('manifest-binding-hash-rejected',true);
  changeBinding({profile:'gravity-gate-webgpu-v1'},()=>command('validate',[game],'GAME_SDK_PROFILE'));check('game-sdk-profile-mismatch-rejected',true);
  const manifestFile=path.join(sdk,'browser-sdk.json'),badProfile=JSON.stringify({...readJson(manifestFile),profile:'unsupported'});
  replaceTemporarily(manifestFile,badProfile,()=>changeBinding({sdkManifestSha256:hash(badProfile)},()=>command('validate',[game],'SDK_PROFILE')));check('unsupported-sdk-profile-rejected',true);
  // Windows directory junctions exercise the same inventory boundary without file-symlink privileges.
  const lib=path.join(sdk,'lib'),libBackup=path.join(output,'original-lib'),linkTarget=path.join(output,'reference-lib'),linkKind=process.platform==='win32'?'junction':'dir';
  assert([lib,libBackup,linkTarget].every(file=>inside(output,file)));copy(lib,linkTarget);fs.renameSync(lib,libBackup);let linked=false;
  try{fs.symlinkSync(linkTarget,lib,linkKind);linked=true;command('validate',[game],'SDK_REDIRECTED_PATH');}finally{if(linked)fs.unlinkSync(lib);fs.renameSync(libBackup,lib);}check('redirected-dll-directory-rejected',true);
  const redirect=path.join(output,'redirect'),destination=path.join(output,'redirect-target');fs.mkdirSync(destination);fs.symlinkSync(destination,redirect,linkKind);
  try{command('assemble',[game,native,path.join(redirect,'site')],'OUTPUT_REDIRECTED');}finally{fs.unlinkSync(redirect);}check('redirected-output-ancestor-rejected',true);
  command('validate',[game,sdk,sdkHash]);check('sdk-restored-after-negative-cases',hash(fs.readFileSync(manifestFile))===sdkHash&&fs.readFileSync(dll).equals(dllBytes));

  // The recorded Motion publication has both time and rejectFrame roles. Only an explicit time map
  // is selected; neither adding a game nor assembly may turn every HistoryClock into elapsed time.
  const clockSource=path.join(repository,'artifacts/webgpu-linux/surface-uv-motion-20261011/motion-published');
  if(fs.existsSync(path.join(clockSource,'plan/authoring.manifest.json'))){
  const clockManifest=readJson(path.join(clockSource,'plan/authoring.manifest.json'));
  const time={passId:'geometry-vertices',name:'time'},rejectFrame={passId:'geometry-resolve',name:'rejectFrame'};
  check('real-motion-clock-roles-available',clockManifest.plan.passes.some(p=>p.id===time.passId&&p.historyClocks?.includes(time.name))
    &&clockManifest.plan.passes.some(p=>p.id===rejectFrame.passId&&p.historyClocks?.includes(rejectFrame.name)));
  const clockGame=path.join(output,'ClockGame');command('new',[sdk,clockGame]);
  for(const name of ['plan','shaders','scene.json','meshes.json']){fs.rmSync(path.join(clockGame,'Rendering',name),{recursive:true,force:true});copy(path.join(clockSource,name),path.join(clockGame,'Rendering',name));}
  const clockDefault=path.join(output,'assembled-clock-default');command('assemble',[clockGame,native,clockDefault]);verifyPayload(clockDefault);
  check('history-clock-roles-do-not-auto-map',readJson(path.join(clockDefault,'webgpu-game.json')).clocks.length===0);
  const settings=path.join(clockGame,'browser-render.json');write(settings,JSON.stringify({schemaVersion:1,clocks:[time]}));
  const clockOut=path.join(output,'assembled-clock-explicit');command('assemble',[clockGame,native,clockOut]);verifyPayload(clockOut);
  check('explicit-time-clock-only-reject-frame-retained',JSON.stringify(readJson(path.join(clockOut,'webgpu-game.json')).clocks)===JSON.stringify([time])
    &&readJson(path.join(clockOut,'plan/authoring.manifest.json')).plan.passes.find(p=>p.id===rejectFrame.passId).uniforms.rejectFrame[0]===0);
  replaceTemporarily(settings,JSON.stringify({schemaVersion:1,clocks:[{passId:'lighting',name:'gain'}]}),()=>command('assemble',[clockGame,native,path.join(output,'rejected-clock-role')],'RENDER_CLOCK_BINDING'));
  replaceTemporarily(settings,JSON.stringify({schemaVersion:1,clocks:[time,time]}),()=>command('assemble',[clockGame,native,path.join(output,'rejected-clock-duplicate')],'RENDER_CLOCK_BINDING'));
  check('clock-role-and-duplicate-binding-rejected',true);
  report.clockPublication={source:clockSource,planSha256:clockManifest.planSha256,explicit:[time],unmapped:rejectFrame};
  }else{
    report.skipped=[{checks:['real-motion-clock-roles-available','history-clock-roles-do-not-auto-map','explicit-time-clock-only-reject-frame-retained','clock-role-and-duplicate-binding-rejected'],reason:'Recorded Motion clock publication is not present in this checkout',source:clockSource}];
    // Verify the general mapping contract against this run's real cooked publication, while keeping
    // the unavailable Motion/rejectFrame-specific evidence explicitly separate.
    const clockGame=path.join(output,'ClockGame');command('new',[sdk,clockGame]);
    const selected=manifest.plan.passes.flatMap(p=>(p.historyClocks||[]).filter(name=>manifest.passes.find(m=>m.id===p.id)?.uniforms.find(u=>u.name===name)?.count===1).map(name=>({passId:p.id,name})))[0];
    assert.ok(selected,'Input publication needs a scalar HistoryClock');
    const clockDefault=path.join(output,'assembled-clock-default');command('assemble',[clockGame,native,clockDefault]);verifyPayload(clockDefault);
    check('current-publication-history-clocks-do-not-auto-map',readJson(path.join(clockDefault,'webgpu-game.json')).clocks.length===0);
    const settings=path.join(clockGame,'browser-render.json');write(settings,JSON.stringify({schemaVersion:1,clocks:[selected]}));
    const clockOut=path.join(output,'assembled-clock-explicit');command('assemble',[clockGame,native,clockOut]);verifyPayload(clockOut);
    check('current-publication-explicit-clock-only-and-author-values-retained',JSON.stringify(readJson(path.join(clockOut,'webgpu-game.json')).clocks)===JSON.stringify([selected])
      &&fs.readFileSync(path.join(clockOut,'plan/authoring.manifest.json')).equals(fs.readFileSync(path.join(site,'plan/authoring.manifest.json'))));
    replaceTemporarily(settings,JSON.stringify({schemaVersion:1,clocks:[{passId:'missing-clock-role',name:'missing'}]}),()=>command('assemble',[clockGame,native,path.join(output,'rejected-clock-role')],'RENDER_CLOCK_BINDING'));
    replaceTemporarily(settings,JSON.stringify({schemaVersion:1,clocks:[selected,selected]}),()=>command('assemble',[clockGame,native,path.join(output,'rejected-clock-duplicate')],'RENDER_CLOCK_BINDING'));
    check('current-publication-invalid-and-duplicate-clock-bindings-rejected',true);
    report.clockPublication={source:site,planSha256:manifest.planSha256,explicit:[selected],scope:'General SDK clock mapping only; recorded Motion/rejectFrame-specific tests skipped'};
  }

  const legacy=path.join(output,'fixture-legacy-sdk'),legacyGame=path.join(output,'LegacyGame');copy(sdk,legacy);
  copy(path.join(repository,'src/Samples.GravityGate/GravityGateModule.cs'),path.join(legacy,'templates/gravity-gate/GravityGateModule.cs'));
  copy(path.join(repository,'src/Engine.Gameplay.Browser/BrowserExports.cs'),path.join(legacy,'templates/gravity-gate/BrowserExports.cs'));
  for(const name of ['Directory.Build.props','Directory.Build.targets'])write(path.join(legacy,'templates/gravity-gate',name),'<Project />\n');
  const contentNames=['gravity-gate-material.gltf','gravity-gate-prefab.json','manifest.json','sound-cues.json'];
  for(const name of contentNames){copy(path.join(repository,'assets/gameplay',name),path.join(legacy,'templates/gravity-gate/Content',name));copy(path.join(repository,'assets/gameplay',name),path.join(legacy,'web/Content',name));}
  write(path.join(legacy,'web/webgpu-game.json'),JSON.stringify({schemaVersion:1,profile:'gravity-gate-v1',runtime:'NativeAOT-LLVM',assetHash:'0'.repeat(64),verificationFixture:true}));
  inventory(legacy,'gravity-gate-webgpu-v1');
  command('new',[legacy,legacyGame]);command('validate',[legacyGame]);
  const legacyOut=path.join(output,'assembled-legacy');command('assemble',[legacyGame,native,legacyOut]);verifyPayload(legacyOut);
  const assetHash=hash(contentNames.map(name=>name+'='+hash(fs.readFileSync(path.join(legacyGame,'Content',name)))).join('\n'));
  check('legacy-scaffold-and-assemble-branch',readJson(path.join(legacyGame,'browser-game.json')).profile==='gravity-gate-webgpu-v1'
    &&fs.readFileSync(path.join(legacyGame,'BrowserExports.cs')).equals(fs.readFileSync(path.join(repository,'src/Engine.Gameplay.Browser/BrowserExports.cs')))
    &&readJson(path.join(legacyOut,'webgpu-game.json')).assetHash===assetHash);
  report.legacy={scope:'Old module/C ABI scaffold and content assembly with fixture runtime; no legacy game execution',assetHash};
  report.status='passed';
}catch(error){report.error=error.stack||String(error);process.exitCode=1;}
finally{
  report.checkCount=checks.length;report.failed=checks.filter(c=>!c.passed).length;
  write(path.join(output,'commands.json'),JSON.stringify(commands,null,2)+'\n');write(path.join(output,'report.json'),JSON.stringify(report,null,2)+'\n');
  console.log(`Browser SDK boundary ${report.status}: ${checks.filter(c=>c.passed).length}/${checks.length}`);
}
