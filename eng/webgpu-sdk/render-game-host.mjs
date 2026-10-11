const finite=x=>Number.isFinite(x)&&Number.isFinite(Math.fround(x));
const numbers=(v,n)=>Array.isArray(v)&&v.length===n&&v.every(finite);
const identifier=s=>typeof s==='string'&&/^[A-Za-z0-9_-]{1,64}$/.test(s);
const fields=(o,n)=>o&&typeof o==='object'&&!Array.isArray(o)&&Object.keys(o).sort().join()===n.slice().sort().join();
const fail=code=>new Error('BROWSER_RENDER_'+code);
const utf8=new TextEncoder();

/** Owns copies of WASM proposals and commits C# state only after the renderer commits its frame. */
export class BrowserRenderHost {
  constructor(module,renderer,frame,clocks=[]){
    this.module=module;this.renderer=renderer;this.frame=structuredClone(frame);this.clocks=structuredClone(clocks);
    this.tick=0;this.timeSeconds=0;this.busy=false;this.pending=null;this.dead=false;
    const seen=new Set();for(const c of this.clocks){const p=renderer.authoring?.passes.get(c.passId),u=p?.metadata.uniforms.find(u=>u.name===c.name),key=c.passId+'/'+c.name;
      if(!fields(c,['passId','name'])||seen.has(key)||u?.count!==1||!p.recipe.historyClocks?.includes(c.name))throw fail('CLOCK_BINDING');seen.add(key);}
    this.check(module._engine_render_init());
  }
  check(result){if(result!==1)throw fail(this.module.UTF8ToString(this.module._engine_render_error())||'EXPORT');}
  callText(name,value){const bytes=utf8.encode(JSON.stringify(value));if(bytes.length>1048576)throw fail('INPUT_BOUNDS');
    const m=this.module,p=m._engine_alloc(bytes.length+1);if(!p)throw fail('ALLOCATION');
    try{m.HEAPU8.set(bytes,p);this.check(m[name](p,bytes.length));}finally{m._engine_free(p);}}
  prepare(deltaSeconds,input=[]){
    if(this.dead||this.busy||this.pending)throw fail('BUSY');
    this.callText('_engine_render_prepare',{deltaSeconds,input,frameUniform:this.frame.uniform});
    const sequence=this.module._engine_render_sequence();let proposal;
    try{
      // UTF8ToString creates an owned JS string before any await or subsequent export can grow WASM memory.
      const pointer=this.module._engine_render_proposal();if(!pointer)throw fail('PROPOSAL');
      const json=this.module.UTF8ToString(pointer);if(utf8.encode(json).length>1048576)throw fail('PROPOSAL_BOUNDS');proposal=JSON.parse(json);
      if(!fields(proposal,['schemaVersion','sequence','tick','timeSeconds','state','frameUniform','instances','uniforms'])||proposal.schemaVersion!==1
        ||!Number.isInteger(proposal.sequence)||proposal.sequence!==sequence||proposal.sequence<1||proposal.sequence>2147483647||proposal.tick!==this.tick+1
        ||!Number.isFinite(proposal.timeSeconds)||proposal.timeSeconds!==this.timeSeconds+deltaSeconds||typeof proposal.state!=='string'
        ||proposal.frameUniform!==null&&!numbers(proposal.frameUniform,52)||!Array.isArray(proposal.instances)||proposal.instances.length>32
        ||!Array.isArray(proposal.uniforms)||proposal.uniforms.length>96)throw fail('PROPOSAL');
      const frame=structuredClone(this.frame),objects=new Set(),uniforms=structuredClone(proposal.uniforms),names=new Set();
      if(proposal.frameUniform!==null)frame.uniform=proposal.frameUniform.slice();
      for(const i of proposal.instances){const instance=frame.instances.find(x=>x.objectId===i.objectId);
        if(!fields(i,['objectId','values'])||!Number.isInteger(i.objectId)||i.objectId<1||i.objectId>0xffffffff||objects.has(i.objectId)||!instance||!numbers(i.values,40))throw fail('INSTANCE');
        objects.add(i.objectId);instance.values=i.values.slice();}
      for(const u of uniforms){const key=u.passId+'/'+u.name;if(!fields(u,['passId','name','values'])||!identifier(u.passId)||!identifier(u.name)||names.has(key)||!Array.isArray(u.values)||u.values.length<1||u.values.length>4||!u.values.every(finite))throw fail('UNIFORM');names.add(key);}
      for(const c of this.clocks){const key=c.passId+'/'+c.name;if(names.has(key))throw fail('CLOCK_OVERRIDE');uniforms.push({...c,values:[proposal.timeSeconds]});}
      if(uniforms.length>96)throw fail('UNIFORM');
      if(frame.motion){frame.motion.binding.tick=proposal.tick;frame.motion.resetReason=null;}
      this.pending={proposal,frame,uniforms};return structuredClone(proposal);
    }catch(error){this.check(this.module._engine_render_discard(sequence));throw error;}
  }
  /** Retry keeps the same owned proposal, input edges, clock and module evaluation. */
  async draw(present=true){
    if(this.dead||this.busy||!this.pending)throw fail('BUSY');this.busy=true;
    const pending=this.pending;
    try{
      await this.renderer.drawUpdate(pending.frame,pending.uniforms,present);
      // The matching C# commit path is an allocation-free swap. The Host serializes all exports while drawing.
      this.check(this.module._engine_render_commit(pending.proposal.sequence));
      this.frame=pending.frame;this.tick=pending.proposal.tick;this.timeSeconds=pending.proposal.timeSeconds;this.pending=null;
      return this.tick;
    }finally{this.busy=false;}
  }
  discard(){if(this.dead||this.busy||!this.pending)throw fail('BUSY');this.check(this.module._engine_render_discard(this.pending.proposal.sequence));this.pending=null;}
  state(){if(this.dead||this.busy)throw fail('BUSY');const p=this.module._engine_render_state();if(!p)throw fail('STATE');return this.module.UTF8ToString(p);}
  async dispose(){if(this.busy)throw fail('BUSY');if(this.dead)return;if(this.pending)this.discard();this.check(this.module._engine_render_dispose());this.dead=true;await this.renderer.dispose();}
}
