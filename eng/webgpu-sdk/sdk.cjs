// Browser SDK inventory and game scaffolding; source snapshots never enter the Compile graph.
const fs=require('node:fs'),path=require('node:path'),crypto=require('node:crypto');
const hash=bytes=>crypto.createHash('sha256').update(bytes).digest('hex');
function inside(parent,child){const relative=path.relative(parent,child);return !relative||(!relative.startsWith('..'+path.sep)&&relative!=='..'&&!path.isAbsolute(relative));}
function ancestors(target){for(let current=target;;current=path.dirname(current)){if(fs.existsSync(current)&&fs.lstatSync(current).isSymbolicLink())throw new Error('OUTPUT_REDIRECTED');if(path.dirname(current)===current)break;}}
function files(root,relative=''){
 return fs.readdirSync(path.join(root,relative),{withFileTypes:true}).flatMap(entry=>{
  const name=relative?relative+'/'+entry.name:entry.name,full=path.join(root,name);
  if(entry.isSymbolicLink()||fs.lstatSync(full).isSymbolicLink())throw new Error('SDK_REDIRECTED_PATH');
  if(entry.isDirectory())return name==='sources'?[]:files(root,name);
  if(!entry.isFile())throw new Error('SDK_FILE_KIND');return[name];
 }).sort();
}
function validate(root,expected){
 root=fs.realpathSync(root);const manifestPath=path.join(root,'browser-sdk.json'),bytes=fs.readFileSync(manifestPath);
 if(bytes.length>1048576||hash(bytes)!==expected)throw new Error('SDK_BINDING_HASH');
 const m=JSON.parse(bytes);if(m.schemaVersion!==1||!['gravity-gate-webgpu-v1','render-game-webgpu-v1'].includes(m.profile)||m.runtime!=='NativeAOT-LLVM'||!Array.isArray(m.files)||m.files.length>4096)throw new Error('SDK_PROFILE');
 const listed=[];let total=0;for(const file of m.files){
  if(typeof file.path!=='string'||!/^[-A-Za-z0-9_./]+$/.test(file.path)||file.path.startsWith('/')||file.path.split('/').some(x=>!x||x==='.'||x==='..')||file.path.startsWith('sources/')||file.path==='browser-sdk.json'||!Number.isSafeInteger(file.bytes)||file.bytes<0||file.bytes>536870912||!/^[a-f0-9]{64}$/.test(file.sha256))throw new Error('SDK_ENTRY');
  total+=file.bytes;if(total>2147483648)throw new Error('SDK_TOTAL');
  const data=fs.readFileSync(path.join(root,file.path));if(data.length!==file.bytes||hash(data)!==file.sha256)throw new Error('SDK_PAYLOAD '+file.path);listed.push(file.path);
 }
 if(new Set(listed).size!==listed.length||JSON.stringify(listed.sort())!==JSON.stringify(files(root).filter(x=>x!=='browser-sdk.json')))throw new Error('SDK_INVENTORY');return m;
}
function bind(project){
 const binding=JSON.parse(fs.readFileSync(path.join(project,'browser-game.json'),'utf8'));
 if(binding.schemaVersion!==1||!['gravity-gate-webgpu-v1','render-game-webgpu-v1'].includes(binding.profile)||typeof binding.sdkRoot!=='string'||path.isAbsolute(binding.sdkRoot)||!/^[a-f0-9]{64}$/.test(binding.sdkManifestSha256))throw new Error('GAME_SDK_BINDING');
 const root=path.resolve(project,binding.sdkRoot),manifest=validate(root,binding.sdkManifestSha256);if(manifest.profile!==binding.profile)throw new Error('GAME_SDK_PROFILE');return{binding,root};
}
async function rendering(root,out,settings={schemaVersion:1,clocks:[]}){
 for(const name of ['plan','shaders','scene.json','meshes.json']){
  const from=path.join(root,name),to=path.join(out,name);if(!fs.existsSync(from))throw new Error('RENDER_PUBLICATION_MISSING '+name);
  if(fs.existsSync(to))fs.rmSync(to,{recursive:true});fs.cpSync(from,to,{recursive:true});
 }
 const m=JSON.parse(fs.readFileSync(path.join(out,'plan/authoring.manifest.json'))),scene=JSON.parse(fs.readFileSync(path.join(out,'scene.json')));
 if(m.profile!=='render-authoring-webgpu-v1'||!/^([a-f0-9]{64})$/.test(m.planSha256)||!/^([a-f0-9]{64})$/.test(scene.sceneSha256)||![2,3,4,5,6].includes(scene.schemaVersion))throw new Error('RENDER_PUBLICATION_PROFILE');
 if(!settings||Object.keys(settings).some(k=>!['schemaVersion','clocks','temporalCompute','shareTransientResources','compactColourResources','externalColourResources','frustumCulling','screenTileClassification','reuseLayerRaster','reuseFramePreparation','reuseHistoryCopies','geometryTopologyLod','geometryEvaluationLod'].includes(k))||settings.schemaVersion!==1||!Array.isArray(settings.clocks)||settings.clocks.length>96)throw new Error('RENDER_CLOCK_SETTINGS');
 const execution={};
 if(settings.reuseLayerRaster!==undefined){if(typeof settings.reuseLayerRaster!=='boolean')throw new Error('RENDER_EXECUTION_SETTINGS');execution.reuseLayerRaster=settings.reuseLayerRaster;}
 if(settings.reuseFramePreparation!==undefined){if(typeof settings.reuseFramePreparation!=='boolean')throw new Error('RENDER_EXECUTION_SETTINGS');execution.reuseFramePreparation=settings.reuseFramePreparation;}
 if(settings.reuseHistoryCopies!==undefined){if(typeof settings.reuseHistoryCopies!=='boolean')throw new Error('RENDER_EXECUTION_SETTINGS');execution.reuseHistoryCopies=settings.reuseHistoryCopies;}
 if(settings.geometryEvaluationLod!==undefined){if(typeof settings.geometryEvaluationLod!=='boolean')throw new Error('RENDER_EXECUTION_SETTINGS');execution.geometryEvaluationLod=settings.geometryEvaluationLod;}
 if(settings.geometryTopologyLod!==undefined){if(typeof settings.geometryTopologyLod!=='boolean')throw new Error('RENDER_EXECUTION_SETTINGS');execution.geometryTopologyLod=settings.geometryTopologyLod;}
 if(settings.frustumCulling!==undefined){if(typeof settings.frustumCulling!=='boolean')throw new Error('RENDER_EXECUTION_SETTINGS');execution.frustumCulling=settings.frustumCulling;}
 if(settings.screenTileClassification!==undefined){
  const {screenTileBudget}=await import(require('node:url').pathToFileURL(path.join(__dirname,'../web/webgpu-screen-tiles.mjs')).href);
  screenTileBudget(m,1,1,settings.screenTileClassification);execution.screenTileClassification=settings.screenTileClassification;
 }
 if(settings.shareTransientResources!==undefined){if(typeof settings.shareTransientResources!=='boolean')throw new Error('RENDER_EXECUTION_SETTINGS');execution.shareTransientResources=settings.shareTransientResources;}
 if(settings.compactColourResources!==undefined||settings.externalColourResources!==undefined){
  const {planTransientAllocation}=await import(require('node:url').pathToFileURL(path.join(__dirname,'../web/webgpu-transient-allocation.mjs')).href);
  planTransientAllocation(m,1,1,{compactColourResources:settings.compactColourResources===undefined?false:settings.compactColourResources,externalColourResources:settings.externalColourResources===undefined?[]:settings.externalColourResources});
  if(settings.compactColourResources!==undefined)execution.compactColourResources=settings.compactColourResources;
  if(settings.externalColourResources!==undefined)execution.externalColourResources=[...settings.externalColourResources];
 }
 if(settings.temporalCompute!==undefined){
  const {validateTemporalComputeOptions}=await import(require('node:url').pathToFileURL(path.join(__dirname,'../web/webgpu-temporal-compute.mjs')).href);
  validateTemporalComputeOptions(m,settings.temporalCompute);execution.temporalCompute=settings.temporalCompute;
 }
 const seen=new Set(),clocks=settings.clocks.map(c=>{
  if(!c||Object.keys(c).sort().join()!=='name,passId'||typeof c.passId!=='string'||typeof c.name!=='string'||!/^[-A-Za-z0-9_]{1,64}$/.test(c.passId)||!/^[-A-Za-z0-9_]{1,64}$/.test(c.name))throw new Error('RENDER_CLOCK_SETTINGS');
  const key=c.passId+'/'+c.name,p=m.plan.passes.find(x=>x.id===c.passId),uniform=m.passes.find(x=>x.id===c.passId)?.uniforms.find(x=>x.name===c.name);
  if(seen.has(key)||!p?.historyClocks?.includes(c.name)||uniform?.count!==1)throw new Error('RENDER_CLOCK_BINDING '+key);
  seen.add(key);return{passId:c.passId,name:c.name};
 });
 fs.writeFileSync(path.join(out,'webgpu-game.json'),JSON.stringify({schemaVersion:1,profile:'render-game-webgpu-v1',runtime:'NativeAOT-LLVM',planSha256:m.planSha256,sceneSha256:scene.sceneSha256,clocks,...execution},null,2)+'\n');
}
async function main(){
 const [operation,...args]=process.argv.slice(2);
 if(operation==='validate'){const project=path.resolve(args[0]);const bound=bind(project);if(args[1]&&(fs.realpathSync(bound.root)!==fs.realpathSync(args[1])||bound.binding.sdkManifestSha256!==args[2]))throw new Error('SDK_MSBUILD_BINDING');console.log('Browser SDK validated');return;}
 if(operation==='new'){
  const root=path.resolve(args[0]),project=path.resolve(args[1]);const sdkHash=hash(fs.readFileSync(path.join(root,'browser-sdk.json'))),sdk=validate(root,sdkHash),generic=sdk.profile==='render-game-webgpu-v1';
  if(inside(root,project)||inside(project,root))throw new Error('Game and SDK directories must not overlap');ancestors(project);
  if(fs.existsSync(project))throw new Error('Game directory already exists');
  fs.mkdirSync(project,{recursive:true});fs.cpSync(path.join(root,generic?'templates/render-game':'templates/gravity-gate'),project,{recursive:true});
  if(generic){const render=path.join(project,'Rendering');fs.mkdirSync(render);await rendering(path.join(root,'web'),render);fs.writeFileSync(path.join(project,'browser-render.json'),JSON.stringify({schemaVersion:1,clocks:[]},null,2)+'\n');}
  const relative=path.relative(project,root).replaceAll('\\','/');if(!relative||path.isAbsolute(relative))throw new Error('SDK_RELATIVE_BINDING');
  fs.writeFileSync(path.join(project,'browser-game.json'),JSON.stringify({schemaVersion:1,profile:sdk.profile,sdkRoot:relative,sdkManifestSha256:sdkHash},null,2));
  const escaped=relative.replaceAll('&','&amp;').replaceAll('"','&quot;').replaceAll('<','&lt;');
  fs.writeFileSync(path.join(project,'BrowserGame.csproj'),`<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><BrowserSdkRoot>${escaped}/</BrowserSdkRoot><BrowserSdkManifestSha256>${sdkHash}</BrowserSdkManifestSha256></PropertyGroup><Import Project="$(BrowserSdkRoot)build/Browser.props" /></Project>\n`);
  fs.writeFileSync(path.join(project,'NuGet.Config'),`<configuration><packageSources><clear/><add key="browser-sdk" value="${escaped}/packages"/></packageSources></configuration>\n`);
  fs.copyFileSync(path.join(root,'global.json'),path.join(project,'global.json'));console.log(project);return;
 }
 if(operation==='assemble'){
  const project=path.resolve(args[0]),native=path.resolve(args[1]),out=path.resolve(args[2]);const {root,binding}=bind(project);
  if(inside(root,out)||inside(out,root)||inside(project,out)||inside(out,project))throw new Error('Build output overlaps SDK/game inputs');ancestors(out);
  if(fs.existsSync(out))throw new Error('Output already exists');fs.cpSync(path.join(root,'web'),out,{recursive:true});
  for(const name of ['Engine.Gameplay.Browser.js','Engine.Gameplay.Browser.wasm'])fs.copyFileSync(path.join(native,name),path.join(out,name));
  if(binding.profile==='render-game-webgpu-v1'){
   const source=path.join(project,'Rendering');files(source);await rendering(source,out,JSON.parse(fs.readFileSync(path.join(project,'browser-render.json'),'utf8')));
  }else{
   const names=['gravity-gate-material.gltf','gravity-gate-prefab.json','manifest.json','sound-cues.json'];
   for(const name of names)fs.copyFileSync(path.join(project,'Content',name),path.join(out,'Content',name));
   const profile=JSON.parse(fs.readFileSync(path.join(out,'webgpu-game.json'),'utf8'));profile.assetHash=hash(names.map(name=>name+'='+hash(fs.readFileSync(path.join(out,'Content',name)))).join('\n'));
   fs.writeFileSync(path.join(out,'webgpu-game.json'),JSON.stringify(profile,null,2));
  }
  const payload=files(out).filter(x=>x!=='webgpu-payload.json').map(name=>{const bytes=fs.readFileSync(path.join(out,name));return{path:name,bytes:bytes.length,sha256:hash(bytes)};});
  fs.writeFileSync(path.join(out,'webgpu-payload.json'),JSON.stringify(payload,null,2));console.log(out);return;
 }
 throw new Error('Usage: sdk.cjs validate <game> | new <sdk> <new-game> | assemble <game> <native> <new-site>');
}
main().catch(error=>{console.error(error.message);process.exitCode=1;});
