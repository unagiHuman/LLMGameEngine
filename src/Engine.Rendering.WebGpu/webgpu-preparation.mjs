// Immutable products are Device-local. Candidate buffers, textures and bind groups never enter these caches.
const clock=()=>performance.now();
let shaderIterationReported=false;

/** Every started job settles before rejection, so caller rollback cannot race late allocations. */
export async function settledPreparation(items,operation,limit=4){
  if(!Number.isInteger(limit)||limit<1||limit>8)throw new Error('WEBGPU_PREPARATION_CONCURRENCY');
  const results=new Array(items.length),failures=new Array(items.length);let next=0;
  async function worker(){
    for(;;){const index=next++;if(index>=items.length)return;
      try{results[index]=await operation(items[index],index);}catch(error){failures[index]=error;}
    }
  }
  await Promise.allSettled(Array.from({length:Math.min(limit,items.length)},worker));
  const failed=failures.findIndex((_,index)=>Object.hasOwn(failures,index));if(failed>=0)throw failures[failed];
  return results;
}

export class WebGpuPreparation{
  constructor(device,report,limit=4,onProgress=null){
    if(!Number.isInteger(limit)||limit<1||limit>8)throw new Error('WEBGPU_PREPARATION_CONCURRENCY');
    this.device=device;this.limit=limit;this.pending=new Set();this.queue=[];this.requests=[];this.modules=new Map();this.moduleBytes=0;this.pipelines=new Map();this.groupLayouts=new Map();this.pipelineLayouts=new Map();this.identities=new WeakMap();this.nextIdentity=1;this.closed=false;
    this.onProgress=typeof onProgress==='function'?onProgress:null;this.progress={modules:{registered:0,completed:0,failed:0},pipelines:{registered:0,completed:0,failed:0}};
    this.report=report.preparation={concurrencyLimit:limit,scope:'Products using the shared preparation service; CPU wall time, GPU pass time excluded',stages:[],modules:{created:0,hits:0,failed:0},pipelines:{created:0,hits:0,failed:0},layouts:{created:0,hits:0},fetchedArtifacts:0,activeJobs:0,peakActiveJobs:0,activeFetches:0,peakFetches:0,activeDeviceCompilations:0,peakDeviceCompilations:0,cacheEntries:{modules:0,pipelines:0,groupLayouts:0,pipelineLayouts:0},cacheModuleBytes:0,progress:this.progress};
  }
  // Observers do not participate in preparation ownership or failure/rollback decisions.
  notify(event){if(!this.onProgress)return;try{this.onProgress({...event,modules:{...this.progress.modules},pipelines:{...this.progress.pipelines}});}catch{this.report.progressObserverErrors=(this.report.progressObserverErrors||0)+1;}}
  work(name){this.notify({type:'work',name});}
  observe(task,kind){const count=this.progress[kind];count.registered++;this.notify({type:'products'});task.then(()=>{count.completed++;this.notify({type:'products'});},()=>{count.failed++;this.notify({type:'products'});});return task;}
  assertOpen(){if(this.closed)throw new Error('WEBGPU_PREPARATION_STOPPED');}
  identity(value){if(!this.identities.has(value))this.identities.set(value,this.nextIdentity++);return this.identities.get(value);}
  key(value,root=true){
    if(value===undefined)return undefined;if(value===null||typeof value!=='object')return value;
    if(this.identities.has(value))return {deviceProduct:this.identities.get(value)};
    if(Array.isArray(value))return value.map(item=>this.key(item,false));
    return Object.fromEntries(Object.keys(value).filter(name=>!(root&&name==='label')&&value[name]!==undefined).sort().map(name=>[name,this.key(value[name],false)]));
  }
  inventory(){this.report.cacheEntries={modules:this.modules.size,pipelines:this.pipelines.size,groupLayouts:this.groupLayouts.size,pipelineLayouts:this.pipelineLayouts.size};this.report.cacheModuleBytes=this.moduleBytes;}
  trim(cache){while(cache.size>128){const first=cache.keys().next().value;cache.delete(first);}}
  touch(cache,key,value){cache.delete(key);cache.set(key,value);}
  track(task){this.pending.add(task);task.then(()=>this.pending.delete(task),()=>this.pending.delete(task));return task;}
  schedule(operation,queue=this.queue,active='activeDeviceCompilations',peak='peakDeviceCompilations'){this.assertOpen();const task=new Promise((resolve,reject)=>queue.push({operation,resolve,reject}));this.pump(queue,active,peak);return task;}
  pump(queue=this.queue,active='activeDeviceCompilations',peak='peakDeviceCompilations'){
    while(!this.closed&&this.report[active]<this.limit&&queue.length){
      const job=queue.shift();this.report[active]++;this.report[peak]=Math.max(this.report[peak],this.report[active]);
      Promise.resolve().then(job.operation).then(job.resolve,job.reject).finally(()=>{this.report[active]--;this.pump(queue,active,peak);});
    }
  }
  fetchBytes(url){return this.track(this.schedule(async()=>{this.assertOpen();this.report.fetchedArtifacts++;const response=await fetch(url);if(!response.ok){await response.body?.cancel();return {ok:false};}const bytes=await response.arrayBuffer();this.assertOpen();return {ok:true,bytes};},this.requests,'activeFetches','peakFetches'));}
  async stage(name,operation){const started=clock();let passed=false;this.notify({type:'stage',name,status:'pending',completed:0,total:1});try{const value=await operation();passed=true;return value;}finally{this.report.stages.push({name,milliseconds:clock()-started,passed});this.notify({type:'stage',name,status:passed?'complete':'failed',completed:passed?1:0,total:1});}}
  async map(items,operation,progressName=null){
    let completed=0;if(progressName)this.notify({type:'units',name:progressName,completed,total:items.length});
    return settledPreparation(items,async(item,index)=>{this.assertOpen();this.report.activeJobs++;this.report.peakActiveJobs=Math.max(this.report.peakActiveJobs,this.report.activeJobs);
      try{const value=await operation(item,index);completed++;if(progressName)this.notify({type:'units',name:progressName,completed,total:items.length});return value;}finally{this.report.activeJobs--;}
    },this.limit);
  }
  module(code,label){
    this.assertOpen();if(typeof code!=='string')throw new Error('WEBGPU_PREPARATION_CODE');const existing=this.modules.get(code);
    if(!shaderIterationReported&&code.startsWith('// engine.shader-iteration\n')){shaderIterationReported=true;console.warn('GAME_SHADER_ITERATION_ACTIVE: local iteration Shader; release is prohibited.');}
    if(existing){this.report.modules.hits++;this.touch(this.modules,code,existing);return existing.promise;}
    const bytes=new TextEncoder().encode(code).byteLength,entry={bytes,promise:null};
    const task=this.schedule(async()=>{
      this.assertOpen();this.report.modules.created++;const module=this.device.createShaderModule({label,code});this.identity(module);
      const info=await module.getCompilationInfo();this.assertOpen();const errors=info.messages.filter(message=>message.type==='error').map(message=>`${message.lineNum}:${message.linePos} ${message.message}`);
      if(errors.length){const error=new Error(label+': '+errors.join('; '));error.compilationErrors=errors;throw error;}return module;
    }).catch(error=>{this.report.modules.failed++;if(this.modules.get(code)===entry){this.modules.delete(code);this.moduleBytes-=bytes;}this.inventory();throw error;});
    entry.promise=this.track(task);
    // Pending entries may be evicted safely: consumers retain their own Promise until settled.
    if(bytes<=67108864){this.modules.set(code,entry);this.moduleBytes+=bytes;while(this.modules.size>128||this.moduleBytes>67108864){const key=this.modules.keys().next().value;this.moduleBytes-=this.modules.get(key).bytes;this.modules.delete(key);}}
    this.inventory();return this.observe(entry.promise,'modules');
  }
  layout(kind,descriptor){
    this.assertOpen();if(kind==='pipeline')for(const layout of descriptor.bindGroupLayouts)this.identity(layout);
    const cache=kind==='group'?this.groupLayouts:this.pipelineLayouts,key=JSON.stringify(this.key(descriptor)),existing=cache.get(key);
    if(existing){this.report.layouts.hits++;this.touch(cache,key,existing);return existing;}
    const value=kind==='group'?this.device.createBindGroupLayout(descriptor):this.device.createPipelineLayout(descriptor);this.identity(value);cache.set(key,value);this.trim(cache);this.report.layouts.created++;this.inventory();return value;
  }
  groupLayout(descriptor){return this.layout('group',descriptor);}
  pipelineLayout(descriptor){return this.layout('pipeline',descriptor);}
  pipeline(kind,descriptor){
    this.assertOpen();if(descriptor.layout&&descriptor.layout!=='auto')this.identity(descriptor.layout);
    for(const stage of ['vertex','fragment','compute'])if(descriptor[stage]?.module)this.identity(descriptor[stage].module);
    const key=kind+':'+JSON.stringify(this.key(descriptor)),existing=this.pipelines.get(key);
    if(existing){this.report.pipelines.hits++;this.touch(this.pipelines,key,existing);return existing;}
    const task=this.schedule(()=>{this.assertOpen();this.report.pipelines.created++;return kind==='render'?this.device.createRenderPipelineAsync(descriptor):this.device.createComputePipelineAsync(descriptor);}).then(value=>{this.assertOpen();this.identity(value);return value;}).catch(error=>{this.report.pipelines.failed++;if(this.pipelines.get(key)===task)this.pipelines.delete(key);this.inventory();throw error;});
    this.track(task);this.pipelines.set(key,task);this.trim(this.pipelines);this.inventory();return this.observe(task,'pipelines');
  }
  renderPipeline(descriptor){return this.pipeline('render',descriptor);}
  computePipeline(descriptor){return this.pipeline('compute',descriptor);}
  async drain(){while(this.pending.size)await Promise.allSettled([...this.pending]);}
  close(){this.closed=true;for(const job of [...this.queue.splice(0),...this.requests.splice(0)])job.reject(new Error('WEBGPU_PREPARATION_STOPPED'));this.modules.clear();this.moduleBytes=0;this.pipelines.clear();this.groupLayouts.clear();this.pipelineLayouts.clear();this.inventory();}
}
