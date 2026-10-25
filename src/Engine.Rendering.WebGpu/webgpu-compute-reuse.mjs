import {programViewFloatCount} from './webgpu-resources.mjs';
const fail=detail=>new Error('WEBGPU_COMPUTE_REUSE'+(detail?': '+detail:''));
const outputs=r=>[r.output,...(r.computePair?[r.computePair.secondResource]:[])];
const bits=values=>Array.from(new Uint32Array(new Float32Array(values).buffer));

/** Mirror the common C# retained-dependency contract before any GPU allocation. */
export function validateComputeReusePlan(plan,metadata) {
  const cubes=new Set((plan.cubes||[]).map(a=>a.resource));
  const buffers=new Map((plan.buffers||[]).map(b=>[b.resource,b])),producers=new Map();
  for(const r of plan.passes) {
    if(r.updateMode!==undefined&&!['EveryFrame','WhenInputsChange'].includes(r.updateMode))throw fail('update mode');
    if(r.kind==='compute') {
      const destinations=outputs(r);
      if(!r.program||r.program.stage!=='compute'||r.input!=='dummy'||r.auxiliaryInput!=null||r.outputSpace!=='None'
          ||destinations.some(id=>!buffers.has(id)||!(buffers.get(id).usage&2)||producers.has(id))
          ||new Set(destinations).size!==destinations.length||Object.values(r.samples||{}).some(s=>destinations.includes(s.resource)))throw fail('compute fields or destinations');
      const pair=r.program.computePairOutputs;
      if(!!pair!==!!r.computePair||pair&&(pair.first.name!==r.computePair.firstName||pair.second.name!==r.computePair.secondName
          ||destinations.some(id=>buffers.get(id).format!=='Rgba32Float')
          ||JSON.stringify(buffers.get(destinations[0]).extent)!==JSON.stringify(buffers.get(destinations[1]).extent)
          ||buffers.get(destinations[0]).lifetime!==buffers.get(destinations[1]).lifetime))throw fail('compute pair');
    }
    if(r.updateMode==='WhenInputsChange') {
      const m=metadata.find(m=>m.id===r.id);
      if(r.kind!=='compute'||!r.program||outputs(r).some(id=>buffers.get(id)?.lifetime!=='Retained')
          ||r.program.nodes.some(n=>n.operation==='Input'&&n.name!=='uv')||m?.viewUniformFloatCount!==programViewFloatCount(r.program))throw fail('retained outputs and numeric inputs required');
      for(const sample of Object.values(r.samples||{})) {
        if(sample.kind==='textureCube'&&cubes.has(sample.resource))continue;
        const producer=producers.get(sample.resource);
        if(sample.kind!=='storageBuffer'||buffers.get(sample.resource)?.lifetime!=='Retained'
            ||producer?.kind!=='compute'||producer.updateMode!=='WhenInputsChange')throw fail('retained producer required');
      }
    }
    for(const id of outputs(r)){if(producers.has(id))throw fail('duplicate writer');producers.set(id,r);}
  }
}

/** A frame-local decision becomes accepted only after the caller's GPU transaction succeeds. */
export class ComputeReuseState {
  constructor(plan,cubeMetadata=[]) {
    this.cubes=new Map(cubeMetadata.map(a=>[a.resource,a.contentSha256]));
    this.states=new Map();this.producers=new Map();this.pending=new Map();this.reusedResources=new Set();
    for(const r of plan.passes)if(r.updateMode==='WhenInputsChange') {
      this.states.set(r.id,{passId:r.id,valid:false,generation:0,executions:0,reuses:0,reason:'cold',signature:null});
      for(const output of outputs(r))this.producers.set(output,r.id);
    }
  }
  begin(){this.pending.clear();this.reusedResources.clear();}
  execute(pass,extent,view) {
    const state=this.states.get(pass.recipe.id);if(!state)return true;
    if(this.pending.has(state.passId))throw fail('duplicate pass decision');
    const producers=[...new Set(Object.values(pass.recipe.samples||{}).filter(s=>s.kind!=='textureCube').map(s=>this.producers.get(s.resource)))];
    const dependencies=producers.map(id=>{
      const pending=this.pending.get(id);if(!pending)throw fail('producer decision must precede consumer');return [id,pending.generation];
    });
    const assets=[...new Set(Object.values(pass.recipe.samples||{}).filter(s=>s.kind==='textureCube').map(s=>s.resource))].map(id=>{
      const hash=this.cubes.get(id);if(!hash)throw fail('owned Cube identity required');return [id,hash];
    });
    const count=pass.metadata.viewUniformFloatCount||0;
    if(count&&!view)throw fail('view required');
    const signature={uniforms:bits(pass.metadata.uniforms.flatMap(u=>Array.from(pass.uniforms[u.name]))),extent:[...extent],
      view:count?bits(Array.from(view).slice(0,count)):[],dependencies,assets};
    const equal=(a,b)=>JSON.stringify(a)===JSON.stringify(b);
    const execute=!state.valid||!equal(state.signature,signature);
    const reason=!state.valid?state.reason:!equal(state.signature.uniforms,signature.uniforms)?'uniform-input-changed':
      !equal(state.signature.view,signature.view)?'view-input-changed':!equal(state.signature.extent,signature.extent)?'extent-changed':
      !equal(state.signature.assets,signature.assets)?'asset-content-changed':
      !equal(state.signature.dependencies,signature.dependencies)?'producer-generation-changed':'inputs-unchanged';
    this.pending.set(state.passId,{signature,execute,generation:state.generation+Number(execute),reason});
    if(!execute)for(const output of outputs(pass.recipe))this.reusedResources.add(output);
    return execute;
  }
  commit() {
    for(const [id,pending] of this.pending) {
      const state=this.states.get(id);state.signature=pending.signature;state.generation=pending.generation;state.valid=true;
      state.executions+=Number(pending.execute);state.reuses+=Number(!pending.execute);state.reason=pending.reason;
    }
  }
  reset(id) {
    if(id!==undefined&&!this.states.has(id))throw fail('unknown pass');
    for(const state of this.states.values())if(id===undefined||state.passId===id){state.valid=false;state.reason='explicit-reset';}
  }
  inspect(){return [...this.states.values()].map(({signature,...state})=>({...state}));}
}
