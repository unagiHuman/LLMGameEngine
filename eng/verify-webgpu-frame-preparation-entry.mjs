// Actual SDK serialization and browser option entry points in isolated CPU VMs.
// In-memory publication inputs; no SDK export, Native Build/execution or GPU.
import assert from 'node:assert/strict';
import {readFileSync,writeFileSync,existsSync,mkdirSync} from 'node:fs';
import {resolve,dirname} from 'node:path';
import {createHash} from 'node:crypto';
import vm from 'node:vm';
const args=process.argv.slice(2);
if(args.length!==2||args[0]!=='--output'||!args[1])throw new Error('Use --output <new-report.json>');
const output=resolve(args[1]);if(existsSync(output))throw new Error('Use a new output file.');
const sdk=readFileSync(new URL('./webgpu-sdk/sdk.cjs',import.meta.url),'utf8');
const main=readFileSync(new URL('./webgpu-sdk/render-game-main.mjs',import.meta.url),'utf8');
const sdkStart=sdk.indexOf('async function rendering('),sdkEnd=sdk.indexOf('\nasync function main(){',sdkStart);
const entryStart=main.indexOf("  const options={powerPreference:"),entryEnd=main.indexOf('\n  renderer=new WebGpuAuthoringRenderer(',entryStart);
assert.ok(sdkStart>=0&&sdkEnd>sdkStart&&entryStart>=0&&entryEnd>entryStart,'Actual production entry points');
const checks=[],check=(name,passed)=>{assert.ok(passed,name);checks.push({name,passed:true});};
const report={schemaVersion:1,status:'failed',
 scope:'Production SDK rendering() and browser main options/conditions in isolated CPU VMs with in-memory publication input; no SDK export, Native Build/execution, GPU, cache-validity or image/performance certification.',
 sources:{sdkSha256:createHash('sha256').update(sdk).digest('hex'),mainSha256:createHash('sha256').update(main).digest('hex')},checks};
const settings=extra=>({schemaVersion:1,clocks:[],...extra});
const manifest={profile:'render-authoring-webgpu-v1',planSha256:'a'.repeat(64),plan:{passes:[]},passes:[]};
const scene={schemaVersion:6,sceneSha256:'b'.repeat(64)};
async function assemble(value){
 const writes=new Map(),copies=[];
 const fakeFs={existsSync:file=>String(file).startsWith('input/'),cpSync:(from,to)=>copies.push([from,to]),
  readFileSync:file=>{if(String(file).endsWith('authoring.manifest.json'))return Buffer.from(JSON.stringify(manifest));if(String(file).endsWith('scene.json'))return Buffer.from(JSON.stringify(scene));throw Error('Unexpected read '+file);},
  writeFileSync:(file,data)=>writes.set(file,data),rmSync:()=>{throw Error('Unexpected delete');}};
 const render=vm.runInNewContext('('+sdk.slice(sdkStart,sdkEnd)+')',{fs:fakeFs,path:{join:(...parts)=>parts.join('/')},
  require:()=>{throw Error('Unexpected module load in Boolean-only SDK fixture');}});
 await render('input','output',value);
 assert.equal(writes.size,1);assert.equal(copies.length,4);
 return JSON.parse(writes.get('output/webgpu-game.json'));
}
function browser(profile,query=''){
 const context={profile,parameters:new URLSearchParams(query),report:{},navigator:{userAgent:'CPU entry fixture'},startupUi:{preparation(){}},structuredClone};
 vm.createContext(context);vm.runInContext(main.slice(entryStart,entryEnd)+'\nglobalThis.actualOptions=options;',context);
 return {options:context.actualOptions,conditions:context.report.conditions};
}
try{
 const defaultProfile=await assemble(settings({}));
 check('sdk-default-profile-exact',JSON.stringify(defaultProfile)===JSON.stringify({schemaVersion:1,profile:'render-game-webgpu-v1',runtime:'NativeAOT-LLVM',planSha256:manifest.planSha256,sceneSha256:scene.sceneSha256,clocks:[]}));
 check('new-game-default-settings-unchanged',sdk.includes("fs.writeFileSync(path.join(project,'browser-render.json'),JSON.stringify({schemaVersion:1,clocks:[]},null,2)+'\\n')"));
 const defaultBrowser=browser(defaultProfile);
 check('browser-default-option-absent',!Object.hasOwn(defaultBrowser.options,'reuseFramePreparation'));
 check('browser-default-condition-true',defaultBrowser.conditions.reuseFramePreparation===true);
 const explicitOff=browser(defaultProfile,'reuseFramePreparation=false&reuseLayerRaster=true');
 check('default-true-and-explicit-query-false-distinct',defaultBrowser.conditions.reuseFramePreparation===true&&explicitOff.options.reuseFramePreparation===false&&explicitOff.conditions.reuseFramePreparation===false);
 check('frame-preparation-query-leaves-layer-reuse-policy-on',explicitOff.options.reuseLayerRaster===true&&explicitOff.conditions.reuseLayerRaster===true);
 for(const value of [true,false]){
  const profile=await assemble(settings({reuseFramePreparation:value}));
  check('sdk-boolean-'+value+'-retained',Object.hasOwn(profile,'reuseFramePreparation')&&profile.reuseFramePreparation===value);
  check('sdk-boolean-'+value+'-identity',profile.planSha256===defaultProfile.planSha256&&profile.sceneSha256===defaultProfile.sceneSha256);
  const result=browser(profile);
  check('browser-boolean-'+value+'-option',result.options.reuseFramePreparation===value);
  check('browser-boolean-'+value+'-condition',result.conditions.reuseFramePreparation===value);
  const override=browser(profile,'reuseFramePreparation='+!value);
  check('url-overrides-profile-'+value,override.options.reuseFramePreparation===!value&&override.conditions.reuseFramePreparation===!value);
 }
 for(const [name,value] of [['null',null],['string','true'],['false-string','false'],['number',1],['zero',0],['object',{}],['array',[]],['array-value',[true]]]){
  await assert.rejects(assemble(settings({reuseFramePreparation:value})),/RENDER_EXECUTION_SETTINGS/);
  check('sdk-rejects-'+name,true);
  assert.throws(()=>browser({...defaultProfile,reuseFramePreparation:value}),/BROWSER_RENDER_PROFILE/);
  check('browser-rejects-'+name,true);
  assert.throws(()=>browser({...defaultProfile,reuseFramePreparation:value},'reuseFramePreparation=false'),/BROWSER_RENDER_PROFILE/);
  check('url-does-not-hide-invalid-profile-'+name,true);
 }
 for(const key of ['reuseFramePreparations','ReuseFramePreparation','unknown']){
  await assert.rejects(assemble(settings({[key]:true})),/RENDER_CLOCK_SETTINGS/);check('sdk-rejects-unknown-'+key,true);
 }
 for(const [name,value] of [['empty',''],['number','1'],['zero','0'],['uppercase','TRUE'],['capitalized','False'],['null','null'],['undefined','undefined'],['object','{}'],['array','[true]'],['leading-space',' true'],['trailing-space','true ']]){
  assert.throws(()=>browser(defaultProfile,'reuseFramePreparation='+encodeURIComponent(value)),/BROWSER_RENDER_PROFILE/);
  check('url-rejects-'+name,true);
 }
 for(const value of [true,false]){
  const result=browser(defaultProfile,'diagnostics&reuseFramePreparation='+value);
  check('url-boolean-'+value+'-with-default-profile',result.options.reuseFramePreparation===value&&result.conditions.reuseFramePreparation===value);
 }
 const combined=browser({...defaultProfile,reuseFramePreparation:true,frustumCulling:false,screenTileClassification:true,shareTransientResources:false,compactColourResources:true,externalColourResources:['colour']},
  'reuseFramePreparation=false&frustumCulling=true&screenTileClassification=false');
 check('existing-boolean-queries-compatible',combined.options.reuseFramePreparation===false&&combined.options.frustumCulling===true&&combined.options.screenTileClassification===false);
 check('other-execution-options-retained',combined.options.shareTransientResources===false&&combined.options.compactColourResources===true&&JSON.stringify(combined.options.externalColourResources)==='["colour"]');
 report.status='passed';
}catch(error){report.error=String(error.stack||error);process.exitCode=1;}
finally{report.checkCount=checks.length;mkdirSync(dirname(output),{recursive:true});writeFileSync(output,JSON.stringify(report,null,2)+'\n',{flag:'wx'});}
console.log(JSON.stringify({status:report.status,checks:checks.length,output,error:report.error??null}));
