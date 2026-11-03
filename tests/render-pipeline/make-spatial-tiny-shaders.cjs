// Test-only wrappers reuse the production spatial functions while preserving the offscreen effects ABI.
// They are not engine products: production dimensions and checks remain unchanged.
const fs=require('fs'),path=require('path');
const root=path.resolve(__dirname,'../..'),out=path.resolve(process.argv[2]||'');if(!process.argv[2])throw Error('output directory required');fs.mkdirSync(out,{recursive:true});
const base=fs.readFileSync(path.join(root,'assets/shaders/pipeline/effects.slang'),'utf8').replace(/\r\n/g,'\n');
const fsr=fs.readFileSync(path.join(root,'src/Engine.Rendering.Vulkan/Shaders/fsr1-upscale.slang'),'utf8').replace(/\r\n/g,'\n');
const nis=fs.readFileSync(path.join(root,'src/Engine.Rendering.Vulkan/Shaders/nis-upscale.slang'),'utf8').replace(/\r\n/g,'\n');
const header=base.slice(0,base.indexOf('[shader("compute")]'));
const main=base.slice(base.indexOf('[shader("compute")]'));
function replaceMode4(s,replacement){let start=s.indexOf('else if(p.mode==4){');if(start<0)throw Error('mode4 missing');let open=s.indexOf('{',start),depth=1,i=open+1;for(;i<s.length&&depth;i++){if(s[i]==='{')depth++;else if(s[i]==='}')depth--}if(depth)throw Error('mode4 brace');return s.slice(0,start)+replacement+s.slice(i)}
const fsrLicense=fsr.slice(0,fsr.indexOf('[[vk::binding'));let f=fsr.slice(fsr.indexOf('#define AF1 float'),fsr.indexOf('[shader("compute")]'));f=f.replace(/float4 pixel\(int2 xy\)\{[^\n]*\}\n/,'').replace(/params18\./g,'p.');
if(f.includes('float4 pixel('))throw Error('duplicate pixel');
const easu=`else if(p.mode==4){float3 result;float2 dim=float2(p.width,p.height),outDim=float2(p.outWidth,p.outHeight),r=1.0/dim;uint4 c0=asuint(float4(dim/outDim,.5*dim/outDim-.5)),c1=asuint(float4(r,r.x,-r.y)),c2=asuint(float4(-r.x,2*r.y,r.x,2*r.y)),c3=asuint(float4(0,4*r.y,0,0));FsrEasuF(result,tid.xy,c0,c1,c2,c3);v=float4(result,1);}`;
const rcas=`else if(p.mode==4){float3 result;uint4 c=uint4(asuint(exp2(-1.0)),0,0,0);FsrRcasF(result.r,result.g,result.b,tid.xy,c);v=float4(result,1);}`;
fs.writeFileSync(path.join(out,'fsr-tiny-easu.slang'),header+'\n'+f+'\n'+replaceMode4(main,easu));
fs.writeFileSync(path.join(out,'fsr-tiny-rcas.slang'),header+'\n'+f+'\n'+replaceMode4(main,rcas));
let n=nis.replace('#define sl (params18.pad2-0.5)','#define sl (0.5-0.5)').replace('#define NIS_THREAD_GROUP_SIZE 256','#define NIS_THREAD_GROUP_SIZE 64').replace('#define NIS_BLOCK_WIDTH 32','#define NIS_BLOCK_WIDTH 8').replace('#define NIS_BLOCK_HEIGHT 24','#define NIS_BLOCK_HEIGHT 8').replace('if (i < kPhaseCount * 2)','for (; i < kPhaseCount * 2; i += NIS_THREAD_GROUP_SIZE)');
let idx=n.indexOf('[shader("compute")]');if(idx<0)throw Error('NIS main missing');n=n.slice(0,idx);
let effects=base.slice(base.indexOf('float4 pixel(')).replace(/\bp\./g,'params18.').replace('[shader("compute")]\n[numthreads(8,8,1)]\nvoid effectsMain(uint3 tid:SV_DispatchThreadID)','void baseEffects(uint3 tid)');
if(effects.includes('[shader('))throw Error('base entry not removed');
n+='\n'+effects+'\n[shader("compute")]\n[numthreads(8,8,1)]\nvoid effectsMain(uint3 tid:SV_DispatchThreadID,uint3 group:SV_GroupID,uint3 local:SV_GroupThreadID){if(params18.mode==4){NVScaler(group.xy,local.y*8+local.x);return;}baseEffects(tid);}\n';
fs.writeFileSync(path.join(out,'nis-tiny.slang'),n);
