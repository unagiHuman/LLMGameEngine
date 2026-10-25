/** Common GameHost browser transport. No simulation/tick clock is implemented in JavaScript. */
export class WasmGameHost {
  constructor(module){this.module=module;this.dead=false;this.check(module._host_init());}
  check(ok){if(!ok)throw new Error(this.module.UTF8ToString(this.module._host_error())||'HOST_ABI');}
  text(name,value,...args){
    if(this.dead)throw new Error('HOST_DISPOSED');
    const bytes=new TextEncoder().encode(value);if(bytes.length>1048576)throw new Error('HOST_ABI_BOUNDS');
    const p=this.module._host_alloc(bytes.length+1);if(!p)throw new Error('HOST_ALLOCATION');
    try{this.module.HEAPU8.set(bytes,p);this.check(this.module[name](p,bytes.length,...args));}finally{this.module._host_free(p);}
  }
  advance(packet){this.text('_host_advance',JSON.stringify(packet));return this.state();}
  state(){if(this.dead)throw new Error('HOST_DISPOSED');const p=this.module._host_state();this.check(p);return JSON.parse(this.module.UTF8ToString(p));}
  save(){const p=this.module._host_save();this.check(p);return this.module.UTF8ToString(p);}
  restore(value,timestamp){this.text('_host_restore_at',value,timestamp);}
  view(mode){this.check(this.module._host_view(mode));return this.state();}
  pcm(frames){const p=this.module._host_audio(frames);this.check(p);return new Int16Array(this.module.HEAPU8.buffer,p,frames*2).slice();}
  dispose(){if(this.dead)return;this.check(this.module._host_dispose());this.dead=true;}
}

/** Bounded DOM adapter: event order retained; key repeats ignored; touch is an explicit Fire action.
 * CSS positions are mapped to the actual drawing surface. Each source has one aggregated device. */
export class BrowserHostInput {
  constructor(canvas,{cancelled=()=>{},gesture=()=>{}}={}){
    this.canvas=canvas;this.controls=[];this.pointers=[];this.sequence=0;this.held=new Map();this.listeners=[];this.overflow=0;this.right=false;
    const on=(target,name,fn,options)=>{target.addEventListener(name,fn,options);this.listeners.push(()=>target.removeEventListener(name,fn,options));};
    const key=(event,value)=>{
      if(event.target!==canvas||event.repeat)return;
      if(['Space','KeyW','KeyA','KeyS','KeyD','KeyQ','KeyE'].includes(event.code)){
        event.preventDefault();this.control(0,event.code,value);if(value)gesture();
      }
    };
    on(canvas,'keydown',e=>key(e,1));on(canvas,'keyup',e=>key(e,0));
    on(canvas,'contextmenu',e=>e.preventDefault());
    on(canvas,'pointerdown',e=>{e.preventDefault();canvas.focus();gesture();if(e.isTrusted)canvas.setPointerCapture(e.pointerId);
      if(e.pointerType==='touch')this.control(3,'fire',1);else if(e.button===2){this.right=true;this.control(1,'right',1);}
      this.pointer(e,1);
    });
    on(canvas,'pointermove',e=>{if(this.right){this.control(1,'dx',Math.max(-10000,Math.min(10000,Math.round(e.movementX))));this.control(1,'dy',Math.max(-10000,Math.min(10000,Math.round(e.movementY))));}this.pointer(e,0);});
    on(canvas,'pointerup',e=>{if(e.pointerType==='touch')this.control(3,'fire',0);else if(e.button===2){this.right=false;this.control(1,'right',0);}this.pointer(e,2);if(canvas.hasPointerCapture(e.pointerId))canvas.releasePointerCapture(e.pointerId);});
    on(canvas,'pointercancel',()=>{this.cancel();cancelled();});
    on(canvas,'lostpointercapture',()=>{if(this.right||this.held.has('3/fire')){this.cancel();cancelled();}});
    on(window,'blur',()=>{this.cancel();cancelled();});
    on(document,'visibilitychange',()=>{if(document.hidden){this.cancel();cancelled();}});
    // Focus leaving the surface also cancels controls; browser toolbar/button use must never stick WASD.
    on(canvas,'blur',()=>{this.cancel();cancelled();});
  }
  control(source,control,value){
    if(this.controls.length>=1024){this.overflow++;this.cancel();return;}
    this.controls.push({source,control,value});if(source===0||control==='right'||control==='fire'){const key=source+'/'+control;if(value)this.held.set(key,{source,control});else this.held.delete(key);}
  }
  pointer(e,kind){
    if(this.pointers.length>=4096){this.overflow++;this.cancel();return;}
    const r=this.canvas.getBoundingClientRect();
    this.pointers.push({sequence:++this.sequence,source:e.pointerType==='touch'?3:1,id:e.pointerId,kind,
      x:r.width?(e.clientX-r.left)*this.canvas.width/r.width:0,y:r.height?(e.clientY-r.top)*this.canvas.height/r.height:0,button:e.button===2?1:e.button===1?2:0});
  }
  cancel(){
    this.controls=[...this.held.values()].map(v=>({...v,value:0}));this.held.clear();this.right=false;
    this.pointers=[{sequence:++this.sequence,source:1,id:0,kind:4,x:0,y:0,button:0}];
  }
  take(timestamp,paused=false,active=!document.hidden&&document.hasFocus()&&document.activeElement===this.canvas){
    const {width,height}=this.canvas;const result={timestamp,width,height,active,paused,controls:this.controls,pointers:this.pointers};this.controls=[];this.pointers=[];return result;
  }
  dispose(){this.listeners.splice(0).forEach(off=>off());this.cancel();}
}

/** PCM16 stereo from the existing C# AudioMixer. Gesture unlock, bounded 85ms queue, no backlog on stop.
 * Audio is a presentation clock. It never advances GameHost or authoritative simulation. */
export class BrowserHostAudio {
  constructor(pull,{sampleRate=48000,contextFactory=options=>new AudioContext(options)}={}){this.pull=pull;this.sampleRate=sampleRate;this.contextFactory=contextFactory;this.sources=new Set();this.next=0;this.blocks=0;this.frames=0;this.nonzero=0;this.dead=false;}
  async unlock(){if(this.dead)throw new Error('AUDIO_DISPOSED');this.context??=this.contextFactory({sampleRate:this.sampleRate});await this.context.resume();}
  pump(active){
    if(!active){this.stop();return;}
    const c=this.context;if(this.dead||!c||c.state!=='running')return;
    // Drop obsolete scheduled wall-time after focus loss; never mix a long catchup burst.
    this.next=Math.max(this.next,c.currentTime+0.008);
    for(let count=0;count<4&&this.next<c.currentTime+0.065;count++){
      const frames=1024,pcm=this.pull(frames);if(!(pcm instanceof Int16Array)||pcm.length!==frames*2)throw new Error('AUDIO_PCM');
      const buffer=c.createBuffer(2,frames,this.sampleRate);
      for(let channel=0;channel<2;channel++){const output=buffer.getChannelData(channel);for(let i=0;i<frames;i++){const value=pcm[i*2+channel];output[i]=value/32768;if(value)this.nonzero++;}}
      const source=c.createBufferSource();source.buffer=buffer;source.connect(c.destination);source.onended=()=>{this.sources.delete(source);source.disconnect();};this.sources.add(source);source.start(this.next);this.next+=frames/this.sampleRate;this.blocks++;this.frames+=frames;
    }
  }
  stop(){for(const source of this.sources){try{source.stop();}catch{}source.disconnect();}this.sources.clear();this.next=0;}
  async dispose(){if(this.dead)return;this.dead=true;this.stop();await this.context?.close();}
  inspect(){return {state:this.context?.state??'locked',sampleRate:this.sampleRate,deviceRate:this.context?.sampleRate??null,blocks:this.blocks,frames:this.frames,nonzero:this.nonzero,scheduled:this.sources.size,disposed:this.dead};}
}
