// Real SDK scaffold/assembly boundaries. Native JS/WASM are opaque copied inputs;
// this script neither builds/executes Native nor validates WGSL on a GPU.
import fs from 'node:fs';
import path from 'node:path';
import {spawnSync} from 'node:child_process';
import {createHash} from 'node:crypto';
const args=new Map();for(let i=2;i<process.argv.length;i+=2){if(!process.argv[i+1]||args.has(process.argv[i]))throw new Error('Use unique option/value pairs.');args.set(process.argv[i],process.argv[i+1]);}
if(args.size!==3||!args.has('--sdk')||!args.has('--native')||!args.has('--output'))throw new Error('Use --sdk <complete SDK> --native <existing runtime files> --output <new private directory>');
const sdk=fs.realpathSync(args.get('--sdk')),native=fs.realpathSync(args.get('--native')),output=path.resolve(args.get('--output'));
const inside=(parent,child)=>{const relative=path.relative(parent,child);return relative!==''&&!relative.startsWith('..'+path.sep)&&relative!=='..'&&!path.isAbsolute(relative);};
if(fs.existsSync(output)||[sdk,native].some(input=>input===output||inside(input,output)||inside(output,input)))throw new Error('Use new separate output.');
for(let ancestor=path.dirname(output);;ancestor=path.dirname(ancestor)){if(fs.existsSync(ancestor)&&fs.lstatSync(ancestor).isSymbolicLink())throw new Error('Redirected output.');if(path.dirname(ancestor)===ancestor)break;}
fs.mkdirSync(output,{recursive:true});
const sha=bytes=>createHash('sha256').update(bytes).digest('hex'),hash=file=>sha(fs.readFileSync(file)),json=file=>JSON.parse(fs.readFileSync(file,'utf8'));
const tool=path.join(sdk,'tools/sdk.cjs'),manifest=json(path.join(sdk,'web/plan/authoring.manifest.json'));
const pins=manifest.plan.passes.filter(p=>p.kind==='shader').map(p=>p.output).slice(0,2);
if(pins.length!==2||!manifest.plan.buffers.length)throw new Error('Use a publication with two authored Colour outputs and a non-Colour buffer.');
const settings=extra=>({schemaVersion:1,clocks:[],...extra}),cases=[
 ['default-legacy',{},true],['compact-empty-pins',{compactColourResources:true,externalColourResources:[]},true],
 ['compact-two-pins',{compactColourResources:true,externalColourResources:pins},true],['compact-share-off',{compactColourResources:true,shareTransientResources:false,externalColourResources:[]},true],
 ['compact-null',{compactColourResources:null},false],['compact-string',{compactColourResources:'true'},false],
 ['pins-null',{compactColourResources:true,externalColourResources:null},false],['pins-string',{compactColourResources:true,externalColourResources:pins[0]},false],
 ['pins-number-item',{compactColourResources:true,externalColourResources:[1]},false],['pins-duplicate',{compactColourResources:true,externalColourResources:[pins[0],pins[0]]},false],
 ['pins-unknown',{compactColourResources:true,externalColourResources:['no-such-output']},false],
 ['pins-non-colour',{compactColourResources:true,externalColourResources:[manifest.plan.buffers[0].resource]},false],['share-null',{shareTransientResources:null},false]
];
for(const field of ['frustumCulling','screenTileClassification','reuseLayerRaster','reuseFramePreparation'])for(const [label,value,success] of [['true',true,true],['false',false,true],['null',null,false],['string','true',false],['number',1,false],['object',{},false],['array',[],false]])cases.push([field+'-'+label,{[field]:value},success]);
cases.push(['both-enabled',{frustumCulling:true,screenTileClassification:true,compactColourResources:true},true],['both-disabled',{frustumCulling:false,screenTileClassification:false},true]);
cases.push(['reuse-with-existing-policies',{reuseLayerRaster:true,frustumCulling:true,screenTileClassification:true,compactColourResources:true},true],
 ['frame-reuse-with-existing-policies',{reuseFramePreparation:true,reuseLayerRaster:true,frustumCulling:true,screenTileClassification:true,compactColourResources:true},true],
 ['frame-reuse-disabled-with-layer-reuse',{reuseFramePreparation:false,reuseLayerRaster:true},true],
 ['unknown-frame-preparation-setting',{reuseFramePreparations:true},false],
 ['unknown-execution-setting',{reuseLayerRasters:true},false]);
const checks=[],records=[],check=(name,passed)=>{checks.push({name,passed});if(!passed)throw new Error(name);};
function command(arguments_){const r=spawnSync(process.execPath,[tool,...arguments_],{encoding:'utf8',windowsHide:true,timeout:60000,maxBuffer:8388608});if(r.error)throw r.error;return {exitCode:r.status,stdout:r.stdout.trim(),stderr:r.stderr.trim()};}
function noLinks(target){const item=fs.lstatSync(target);if(item.isSymbolicLink())throw new Error('Private cleanup redirected.');if(item.isDirectory())for(const child of fs.readdirSync(target))noLinks(path.join(target,child));}
function cleanup(target){const full=path.resolve(target);if(path.dirname(full)!==output||!path.basename(full).startsWith('case-')||!inside(output,full))throw new Error('Private cleanup escaped output.');if(!fs.existsSync(full))return;if(fs.realpathSync(full)!==full)throw new Error('Private cleanup realpath mismatch.');noLinks(full);fs.rmSync(full,{recursive:true});}
const report={status:'failed',scope:'Real SDK new/assemble/inventory and public execution settings only; existing Native JS/WASM copied byte-exactly, without new build/execution or GPU verification.',source:{sdkRoot:sdk,sdkManifestSha256:hash(path.join(sdk,'browser-sdk.json')),sdkToolSha256:hash(tool),nativeRoot:native,nativeJsSha256:hash(path.join(native,'Engine.Gameplay.Browser.js')),nativeWasmSha256:hash(path.join(native,'Engine.Gameplay.Browser.wasm'))},checks,cases:records};
try{
 for(const [id,extra,success] of cases){
  const game=path.join(output,'case-'+id+'-game'),site=path.join(output,'case-'+id+'-site'),input=settings(extra),record={id,input,expectedSuccess:success};records.push(record);
  try{
   record.scaffold=command(['new',sdk,game]);check(id+'/real-sdk-scaffold',record.scaffold.exitCode===0);
   check(id+'/compatible-default-settings',JSON.stringify(json(path.join(game,'browser-render.json')))===JSON.stringify(settings({})));
   fs.writeFileSync(path.join(game,'browser-render.json'),JSON.stringify(input,null,2)+'\n');record.assembly=command(['assemble',game,native,site]);
   const expectedError=id.startsWith('unknown-')?/RENDER_CLOCK_SETTINGS/:/WEBGPU_TRANSIENT_ALLOCATION|WEBGPU_SCREEN_TILE|RENDER_EXECUTION_SETTINGS/;
   check(id+'/assembly-result',success?record.assembly.exitCode===0:record.assembly.exitCode!==0&&expectedError.test(record.assembly.stderr));
   if(success){
    const profile=json(path.join(site,'webgpu-game.json'));record.profile=profile;
    for(const field of ['compactColourResources','externalColourResources','shareTransientResources','frustumCulling','screenTileClassification','reuseLayerRaster','reuseFramePreparation'])check(id+'/profile-'+field,Object.hasOwn(input,field)?JSON.stringify(profile[field])===JSON.stringify(input[field]):!Object.hasOwn(profile,field));
    check(id+'/author-publication-identities',profile.planSha256===manifest.planSha256&&hash(path.join(site,'plan/authoring.manifest.json'))===hash(path.join(game,'Rendering/plan/authoring.manifest.json')));
    check(id+'/opaque-native-copy-exact',hash(path.join(site,'Engine.Gameplay.Browser.js'))===report.source.nativeJsSha256&&hash(path.join(site,'Engine.Gameplay.Browser.wasm'))===report.source.nativeWasmSha256);
    const payload=json(path.join(site,'webgpu-payload.json'));check(id+'/publication-inventory',new Set(payload.map(p=>p.path)).size===payload.length&&payload.every(p=>{const file=path.resolve(site,p.path);return inside(site,file)&&fs.readFileSync(file).length===p.bytes&&hash(file)===p.sha256;}));
   }
   record.status='passed';
  }finally{cleanup(site);cleanup(game);check(id+'/private-copies-collected',!fs.existsSync(site)&&!fs.existsSync(game));}
 }
 report.status='passed';report.caseCount=records.length;report.checksPassed=checks.length;
}catch(error){report.error=String(error.stack||error);process.exitCode=1;}
finally{fs.writeFileSync(path.join(output,'report.json'),JSON.stringify(report,null,2)+'\n',{flag:'wx'});}
console.log(JSON.stringify({status:report.status,cases:records.length,checks:checks.length,output,error:report.error??null}));
