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
 const m=JSON.parse(bytes);if(m.schemaVersion!==1||m.profile!=='gravity-gate-webgpu-v1'||m.runtime!=='NativeAOT-LLVM'||!Array.isArray(m.files)||m.files.length>4096)throw new Error('SDK_PROFILE');
 const listed=[];let total=0;for(const file of m.files){
  if(typeof file.path!=='string'||!/^[-A-Za-z0-9_./]+$/.test(file.path)||file.path.startsWith('/')||file.path.split('/').some(x=>!x||x==='.'||x==='..')||file.path.startsWith('sources/')||file.path==='browser-sdk.json'||!Number.isSafeInteger(file.bytes)||file.bytes<0||file.bytes>536870912||!/^[a-f0-9]{64}$/.test(file.sha256))throw new Error('SDK_ENTRY');
  total+=file.bytes;if(total>2147483648)throw new Error('SDK_TOTAL');
  const data=fs.readFileSync(path.join(root,file.path));if(data.length!==file.bytes||hash(data)!==file.sha256)throw new Error('SDK_PAYLOAD '+file.path);listed.push(file.path);
 }
 if(new Set(listed).size!==listed.length||JSON.stringify(listed.sort())!==JSON.stringify(files(root).filter(x=>x!=='browser-sdk.json')))throw new Error('SDK_INVENTORY');return m;
}
function bind(project){
 const binding=JSON.parse(fs.readFileSync(path.join(project,'browser-game.json'),'utf8'));
 if(binding.schemaVersion!==1||binding.profile!=='gravity-gate-webgpu-v1'||typeof binding.sdkRoot!=='string'||path.isAbsolute(binding.sdkRoot)||!/^[a-f0-9]{64}$/.test(binding.sdkManifestSha256))throw new Error('GAME_SDK_BINDING');
 const root=path.resolve(project,binding.sdkRoot);validate(root,binding.sdkManifestSha256);return{binding,root};
}
function main(){
 const [operation,...args]=process.argv.slice(2);
 if(operation==='validate'){const project=path.resolve(args[0]);const bound=bind(project);if(args[1]&&(fs.realpathSync(bound.root)!==fs.realpathSync(args[1])||bound.binding.sdkManifestSha256!==args[2]))throw new Error('SDK_MSBUILD_BINDING');console.log('Browser SDK validated');return;}
 if(operation==='new'){
  const root=path.resolve(args[0]),project=path.resolve(args[1]);const sdkHash=hash(fs.readFileSync(path.join(root,'browser-sdk.json')));validate(root,sdkHash);
  if(inside(root,project)||inside(project,root))throw new Error('Game and SDK directories must not overlap');ancestors(project);
  if(fs.existsSync(project))throw new Error('Game directory already exists');
  fs.mkdirSync(project,{recursive:true});fs.cpSync(path.join(root,'templates/gravity-gate'),project,{recursive:true});
  const relative=path.relative(project,root).replaceAll('\\','/');if(!relative||path.isAbsolute(relative))throw new Error('SDK_RELATIVE_BINDING');
  fs.writeFileSync(path.join(project,'browser-game.json'),JSON.stringify({schemaVersion:1,profile:'gravity-gate-webgpu-v1',sdkRoot:relative,sdkManifestSha256:sdkHash},null,2));
  const escaped=relative.replaceAll('&','&amp;').replaceAll('"','&quot;').replaceAll('<','&lt;');
  fs.writeFileSync(path.join(project,'BrowserGame.csproj'),`<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><BrowserSdkRoot>${escaped}/</BrowserSdkRoot><BrowserSdkManifestSha256>${sdkHash}</BrowserSdkManifestSha256></PropertyGroup><Import Project="$(BrowserSdkRoot)build/Browser.props" /></Project>\n`);
  fs.writeFileSync(path.join(project,'NuGet.Config'),`<configuration><packageSources><clear/><add key="browser-sdk" value="${escaped}/packages"/></packageSources></configuration>\n`);
  fs.copyFileSync(path.join(root,'global.json'),path.join(project,'global.json'));console.log(project);return;
 }
 if(operation==='assemble'){
  const project=path.resolve(args[0]),native=path.resolve(args[1]),out=path.resolve(args[2]);const {root}=bind(project);
  if(inside(root,out)||inside(out,root)||inside(project,out)||inside(out,project))throw new Error('Build output overlaps SDK/game inputs');ancestors(out);
  if(fs.existsSync(out))throw new Error('Output already exists');fs.cpSync(path.join(root,'web'),out,{recursive:true});
  for(const name of ['Engine.Gameplay.Browser.js','Engine.Gameplay.Browser.wasm'])fs.copyFileSync(path.join(native,name),path.join(out,name));
  const names=['gravity-gate-material.gltf','gravity-gate-prefab.json','manifest.json','sound-cues.json'];
  for(const name of names)fs.copyFileSync(path.join(project,'Content',name),path.join(out,'Content',name));
  const profile=JSON.parse(fs.readFileSync(path.join(out,'webgpu-game.json'),'utf8'));profile.assetHash=hash(names.map(name=>name+'='+hash(fs.readFileSync(path.join(out,'Content',name)))).join('\n'));
  fs.writeFileSync(path.join(out,'webgpu-game.json'),JSON.stringify(profile,null,2));
  const payload=files(out).filter(x=>x!=='webgpu-payload.json').map(name=>{const bytes=fs.readFileSync(path.join(out,name));return{path:name,bytes:bytes.length,sha256:hash(bytes)};});
  fs.writeFileSync(path.join(out,'webgpu-payload.json'),JSON.stringify(payload,null,2));console.log(out);return;
 }
 throw new Error('Usage: sdk.cjs validate <game> | new <sdk> <new-game> | assemble <game> <native> <new-site>');
}
try{main();}catch(error){console.error(error.message);process.exitCode=1;}
