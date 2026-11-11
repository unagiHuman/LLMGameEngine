import {pathToFileURL} from 'node:url';
const {WebGpuPreparation}=await import(pathToFileURL(process.argv[2]).href);
let calls=0,warnings=[];const old=console.warn;console.warn=(...items)=>warnings.push(items.join(' '));
try{
 const device={createShaderModule(){calls++;return {async getCompilationInfo(){return {messages:[]};}};}};
 const prep=new WebGpuPreparation(device,{});
 await prep.module('@compute @workgroup_size(1) fn main() {}','standard');
 await prep.module('// engine.shader-iteration\n@compute @workgroup_size(1) fn main() {}','iteration');
 await prep.module('// engine.shader-iteration\n@compute @workgroup_size(1) fn main() {}','cached');
 const second=new WebGpuPreparation(device,{});await second.module('// engine.shader-iteration\n@compute @workgroup_size(1) fn main() {}','second owner');second.close();
 if(calls!==3||warnings.length!==1||!warnings[0].includes('GAME_SHADER_ITERATION_ACTIVE')||prep.report.modules.hits!==1)throw new Error(JSON.stringify({calls,warnings,hits:prep.report.modules.hits}));
 console.log(JSON.stringify({calls,warnings,hits:prep.report.modules.hits}));prep.close();
}finally{console.warn=old;}
