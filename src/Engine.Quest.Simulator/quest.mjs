// Simulator-only WebXR subset consumed by Three.js r174. OpenXR uses local metres.
let sample, session;
const stats = {frames:0,select:0,squeeze:0};
function transform([x,y,z,a,b,c,d]) {
  return {position:{x,y,z,w:1},orientation:{x:a,y:b,z:c,w:d},matrix:new Float32Array([
    1-2*(b*b+c*c),2*(a*b+c*d),2*(a*c-b*d),0,
    2*(a*b-c*d),1-2*(a*a+c*c),2*(b*c+a*d),0,
    2*(a*c+b*d),2*(b*c-a*d),1-2*(a*a+b*b),0,x,y,z,1])};
}
function view(p,i,{depthNear:n,depthFar:f}) {
  const [l,r,b,t]=p.slice(7).map(Math.tan);
  return {eye:i?'right':'left',transform:transform(p),projectionMatrix:new Float32Array([
    2/(r-l),0,0,0,0,2/(t-b),0,0,(r+l)/(r-l),(t+b)/(t-b),-(f+n)/(f-n),-1,0,0,-2*n*f/(f-n),0])};
}
function source(handedness,i) {
  return {handedness,targetRayMode:'tracked-pointer',profiles:['oculus-touch-v3','generic-trigger-squeeze-thumbstick'],
    targetRaySpace:{i,offset:0},gripSpace:{i,offset:14},
    gamepad:{mapping:'xr-standard',connected:true,axes:[0,0,0,0],buttons:Array.from({length:6},()=>({value:0,pressed:false,touched:false}))}};
}
class Session {
  listeners=new Map();
  sources=['left','right'].map(source);
  inputSources=[];
  renderState={depthNear:.1,depthFar:100};
  environmentBlendMode='opaque';
  visibilityState='visible';
  enabledFeatures=['local'];
  callbacks=new Set();
  addEventListener(type,fn) {
    if(!this.listeners.has(type)) this.listeners.set(type,new Set());
    this.listeners.get(type).add(fn);
  }
  removeEventListener(type,fn){this.listeners.get(type)?.delete(fn);}
  emit(type,data={}){for(const fn of [...(this.listeners.get(type)||[])])fn({type,target:this,...data});}
  updateRenderState(state){Object.assign(this.renderState,state);}
  async requestReferenceSpace(type){
    if(type!=='local')throw Error('Simulator supports local reference space only');
    return {type};
  }
  requestAnimationFrame(fn) {
    if(this.ended)return 0;
    const id=requestAnimationFrame(time=>{
      this.callbacks.delete(id);
      if(this.ended)return;
      const pose=sample;
      const frame={session:this,predictedDisplayTime:time,
        getViewerPose:()=>({views:pose.eyes.map((p,i)=>view(p,i,this.renderState))}),
        getPose:space=>{
          const hand=pose.hands[space.i];
          return hand?{transform:transform(hand.slice(space.offset))}:null;
        }};
      this.sync(pose.hands,frame);
      fn(time,frame);
      stats.frames++;
    });
    this.callbacks.add(id);
    return id;
  }
  cancelAnimationFrame(id){this.callbacks.delete(id);cancelAnimationFrame(id);}
  sync(hands,frame){
    const next=this.sources.filter((s,i)=>hands[i]);
    const removed=this.inputSources.filter(s=>!next.includes(s));
    const added=next.filter(s=>!this.inputSources.includes(s));
    this.inputSources=next;
    for(const s of removed){
      s.gamepad.connected=false;
      for(const b of s.gamepad.buttons)Object.assign(b,{value:0,pressed:false,touched:false});
    }
    if(added.length||removed.length)this.emit('inputsourceschange',{added,removed});
    hands.forEach((p,i)=>{
      if(!p)return;
      const inputSource=this.sources[i], pad=inputSource.gamepad;
      pad.connected=true;
      pad.axes[2]=p[9]||0;pad.axes[3]=p[10]||0;
      [p[7],p[8],0,p[13],p[11],p[12]].forEach((v,j)=>{
        const button=pad.buttons[j], before=button.pressed;
        Object.assign(button,{value:v||0,pressed:v>.5,touched:v>0});
        if(j>1||before===button.pressed)return;
        const name=j?'squeeze':'select';
        if(button.pressed)stats[name]++;
        this.emit(name+(button.pressed?'start':'end'),{inputSource,frame});
        if(!button.pressed)this.emit(name,{inputSource,frame});
      });
    });
  }
  async end(){
    if(this.ended)return;
    this.ended=true;
    for(const id of this.callbacks)this.cancelAnimationFrame(id);
    this.sync([null,null],null);
    this.emit('end');
    this.listeners.clear();
  }
}
globalThis.XRWebGLLayer=class {
  constructor(session,gl){this.framebuffer=null;this.framebufferWidth=gl.drawingBufferWidth;this.framebufferHeight=gl.drawingBufferHeight;this.ignoreDepthValues=true;}
  getViewport(v){const width=this.framebufferWidth/2;return {x:v.eye==='left'?0:width,y:0,width,height:this.framebufferHeight};}
};
Object.defineProperty(navigator,'xr',{configurable:true,value:{
  isSessionSupported:async mode=>mode==='immersive-vr',
  async requestSession(mode,options={}){
    if(mode!=='immersive-vr'||options.requiredFeatures?.some(f=>f!=='local'))throw Error('Unsupported XR session');
    if(session&&!session.ended)throw Error('XR session already active');
    return session=new Session();
  }
}});
globalThis.questPose=data=>{sample=JSON.parse(data);return 'ready';};
globalThis.questStatus=()=>JSON.stringify({...stats,workshop:globalThis.workshopStats});
globalThis.questBlur=()=>{if(session&&!session.ended)session.sync([null,null],null);};
globalThis.questStop=()=>{session?.end();};
