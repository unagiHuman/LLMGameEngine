const finite=x=>Number.isFinite(x)&&Number.isFinite(Math.fround(x));
const fail=code=>new Error('BROWSER_CAMERA_'+code);
const dot=(a,b)=>a.reduce((sum,v,i)=>sum+v*b[i],0);
const cross=(a,b)=>[a[1]*b[2]-a[2]*b[1],a[2]*b[0]-a[0]*b[2],a[0]*b[1]-a[1]*b[0]];
const normalize=v=>{const n=Math.hypot(...v);if(!finite(n)||n<1e-8)throw fail('DIRECTION');return v.map(x=>x/n);};
const uniform=v=>{if(!Array.isArray(v)||v.length!==52||!v.every(finite))throw fail('UNIFORM');return v.slice();};
const modes=new Set(['source','plane','fly']);
export const cameraKeys=new Set(['KeyW','KeyA','KeyS','KeyD','KeyQ','KeyE','Space','ControlLeft','ControlRight','ShiftLeft','ShiftRight']);
export const editableTarget=target=>!!target?.closest?.('input,textarea,select,button,[contenteditable]:not([contenteditable="false"])');

// System.Numerics uses row vectors and row-major packed matrices. Retain the authored
// projection (including its Vulkan Y flip and WebGPU-compatible 0..1 device depth).
function multiply(a,b){return Array.from({length:16},(_,i)=>{const r=i>>2,c=i%4;return a[r*4]*b[c]+a[r*4+1]*b[c+4]+a[r*4+2]*b[c+8]+a[r*4+3]*b[c+12];});}
function invert(m){
  const a=Array.from({length:4},(_,r)=>[...m.slice(r*4,r*4+4),...Array.from({length:4},(_,c)=>Number(r===c))]);
  for(let c=0;c<4;c++){
    let p=c;for(let r=c+1;r<4;r++)if(Math.abs(a[r][c])>Math.abs(a[p][c]))p=r;
    const divisor=a[p][c];if(!finite(divisor)||Math.abs(divisor)<1e-12)throw fail('PROJECTION');
    [a[c],a[p]]=[a[p],a[c]];for(let j=0;j<8;j++)a[c][j]/=divisor;
    for(let r=0;r<4;r++)if(r!==c){const value=a[r][c];for(let j=0;j<8;j++)a[r][j]-=value*a[c][j];}
  }
  const result=a.flatMap(r=>r.slice(4));if(!result.every(finite))throw fail('PROJECTION');return result;
}
function view(eye,backward){
  const z=normalize(backward),up=Math.abs(z[1])>.999?[0,0,1]:[0,1,0],x=normalize(cross(up,z)),y=cross(z,x);
  return [x[0],y[0],z[0],0,x[1],y[1],z[1],0,x[2],y[2],z[2],0,-dot(x,eye),-dot(y,eye),-dot(z,eye),1];
}
function pose(v){const forward=normalize(v.slice(36,39).map(x=>-x));return {eye:v.slice(32,35),yaw:Math.atan2(forward[0],-forward[2]),pitch:Math.asin(Math.max(-1,Math.min(1,forward[1])))};}
function projection(v){const p=multiply(invert(view(v.slice(32,35),v.slice(36,39))),v.slice(0,16));invert(p);return p;}
function direction(p){const c=Math.cos(p.pitch);return [Math.sin(p.yaw)*c,Math.sin(p.pitch),-Math.cos(p.yaw)*c];}

/** Camera is a frame proposal. Input arriving during draw is retained for the following frame;
 * accepted position and mode change only after Native state and GPU History have committed. */
export class BrowserCamera {
  constructor(initialUniform){
    this.initial=uniform(initialUniform);this.mode='source';this.acceptedMode='source';this.acceptedPose=pose(this.initial);
    this.acceptedProjection=null;this.look=[0,0];this.lookVersion=0;this.resetVersion=0;this.acceptedReset=0;this.pending=null;this.dead=false;
  }
  setMode(mode){if(this.dead||!modes.has(mode))throw fail('MODE');this.mode=mode;this.clearInput();}
  reset(){if(this.dead)throw fail('DISPOSED');this.resetVersion++;this.clearInput();}
  rotate(x,y){if(this.dead||!finite(x)||!finite(y))throw fail('LOOK');if(this.mode!=='source'){this.look[0]+=Math.max(-2000,Math.min(2000,x));this.look[1]+=Math.max(-2000,Math.min(2000,y));}}
  clearInput(){this.look=[0,0];this.lookVersion++;}
  get active(){return this.mode!=='source';}
  propose(seconds,acceptedUniform,size,keys=new Set()){
    if(this.dead||this.pending)throw fail('BUSY');
    if(!finite(seconds)||seconds<0||seconds>.1||!Array.isArray(size)||size.length!==2||!size.every(x=>Number.isInteger(x)&&x>0&&x<=32768))throw fail('INPUT');
    const source=uniform(acceptedUniform),mode=this.mode,look=this.look.slice(),reset=this.resetVersion!==this.acceptedReset;
    const cut=mode!==this.acceptedMode||reset;
    let nextPose=structuredClone(this.acceptedPose),nextProjection=this.acceptedProjection?.slice(),values=null;
    if(mode!=='source'){
      if(reset){nextPose=pose(this.initial);nextProjection=projection(this.initial);}
      else if(this.acceptedMode==='source'){nextPose=pose(source);nextProjection=projection(source);}
      nextPose.yaw+=look[0]*.003;nextPose.pitch=Math.max(-Math.PI/2+.01,Math.min(Math.PI/2-.01,nextPose.pitch-look[1]*.003));
      const forward=mode==='plane'?[Math.sin(nextPose.yaw),0,-Math.cos(nextPose.yaw)]:direction(nextPose),right=[Math.cos(nextPose.yaw),0,Math.sin(nextPose.yaw)];
      const x=Number(keys.has('KeyD'))-Number(keys.has('KeyA')),z=Number(keys.has('KeyW'))-Number(keys.has('KeyS'));
      const y=mode==='fly'?Number(keys.has('KeyE')||keys.has('Space'))-Number(keys.has('KeyQ')||keys.has('ControlLeft')||keys.has('ControlRight')):0;
      const movement=forward.map((v,i)=>v*z+right[i]*x+(i===1?y:0)),length=Math.hypot(...movement);
      const speed=4*(keys.has('ShiftLeft')||keys.has('ShiftRight')?4:1);
      if(length)nextPose.eye=nextPose.eye.map((v,i)=>v+movement[i]/length*speed*seconds);
      if(nextPose.eye.some(v=>!finite(v)||Math.abs(v)>1000000))throw fail('POSITION');
      const p=nextProjection.slice();p[0]=Math.abs(p[5])/(size[0]/size[1]);invert(p);
      const backward=direction(nextPose).map(v=>-v);values=source.slice();
      values.splice(0,16,...multiply(view(nextPose.eye,backward),p).map(Math.fround));
      values.splice(32,3,...nextPose.eye.map(Math.fround));values.splice(36,3,...backward.map(Math.fround));uniform(values);
    }
    const candidate={mode,pose:nextPose,projection:nextProjection,look,lookVersion:this.lookVersion,resetVersion:this.resetVersion,uniform:values,cut};
    this.pending=candidate;return {uniform:values?.slice()??null,cut};
  }
  commit(acceptedUniform){
    if(this.dead||!this.pending)throw fail('BUSY');const v=uniform(acceptedUniform),p=this.pending;
    this.acceptedMode=p.mode;this.acceptedPose=pose(v);this.acceptedProjection=p.projection;
    // Preserve mouse events received while the GPU was processing this candidate.
    if(this.lookVersion===p.lookVersion)this.look=this.look.map((v,i)=>v-p.look[i]);this.acceptedReset=p.resetVersion;this.pending=null;
  }
  discard(){if(this.dead||!this.pending)throw fail('BUSY');this.pending=null;}
  inspect(){return {mode:this.mode,acceptedMode:this.acceptedMode,position:this.acceptedPose.eye.slice(),pending:!!this.pending};}
  dispose(){this.dead=true;this.pending=null;this.clearInput();}
}

/** Owns all keyboard/pointer listeners. Form controls never drive the game or camera. */
export function bindBrowserCamera(canvas,camera,{window:win=globalThis,document:doc=globalThis.document,changed=()=>{}}={}){
  const keys=new Set(),listeners=[],listen=(target,type,handler,options)=>{target.addEventListener(type,handler,options);listeners.push(()=>target.removeEventListener(type,handler,options));};
  const panel=doc.createElement('section');panel.id='camera-controls';
  panel.innerHTML='<label for="camera-mode">移動モード</label> <select id="camera-mode"><option value="source">シーンのカメラ</option><option value="plane">平面移動</option><option value="fly">フリーカメラ</option></select> <button id="camera-reset" type="button">元の位置に戻る</button><p id="camera-help">シーンに設定されたカメラで再生します。</p>';
  panel.style.cssText='padding:.65rem 1.5rem;background:#102530;color:#e7eef3;font:inherit';
  const select=panel.querySelector('select'),reset=panel.querySelector('button'),help=panel.querySelector('p');
  for(const control of [select,reset])control.style.cssText='padding:.4rem .65rem;background:#142b38;color:#e7eef3;border:1px solid #385362;border-radius:.4rem;font:inherit';
  help.style.cssText='margin:.5rem 0 0;color:#a9c0cb;font-size:.9rem';
  canvas.insertAdjacentElement('afterend',panel);const oldTabIndex=canvas.getAttribute('tabindex');canvas.tabIndex=0;
  let drag=null,dead=false;
  const clear=()=>{keys.clear();camera.clearInput();if(drag!==null){try{canvas.releasePointerCapture(drag);}catch{}drag=null;}};
  const notify=()=>changed(camera.inspect());
  listen(select,'change',()=>{clear();camera.setMode(select.value);reset.disabled=!camera.active;help.textContent=camera.active?(camera.mode==='plane'?'WASDで水平移動、ドラッグで視点を回転。Shiftで速く移動します。高さは固定です。':'WASDで前後左右、Q/E または Ctrl/Spaceで上下移動。ドラッグで視点を回転、Shiftで速く移動します。'):'シーンに設定されたカメラで再生します。';canvas.focus({preventScroll:true});notify();});
  listen(reset,'click',()=>{clear();camera.reset();canvas.focus({preventScroll:true});notify();});reset.disabled=true;
  listen(win,'keydown',event=>{
    if(dead||event.isComposing||editableTarget(event.target)||editableTarget(doc.activeElement))return;
    if(/^[A-Za-z0-9_-]{1,64}$/.test(event.code)&&(keys.has(event.code)||keys.size<32))keys.add(event.code);
    if(camera.active&&cameraKeys.has(event.code))event.preventDefault();
  });
  listen(win,'keyup',event=>{keys.delete(event.code);if(camera.active&&cameraKeys.has(event.code)&&!editableTarget(event.target))event.preventDefault();});
  listen(win,'blur',clear);listen(doc,'visibilitychange',()=>{if(doc.hidden)clear();});listen(doc,'focusin',event=>{if(editableTarget(event.target))clear();});
  listen(canvas,'pointerdown',event=>{if(!camera.active||event.button!==0||drag!==null)return;event.preventDefault();canvas.focus({preventScroll:true});drag=event.pointerId;canvas.setPointerCapture(drag);});
  listen(canvas,'pointermove',event=>{if(event.pointerId!==drag)return;camera.rotate(event.movementX,event.movementY);});
  for(const type of ['pointerup','pointercancel','lostpointercapture'])listen(canvas,type,event=>{if(event.pointerId===drag){try{canvas.releasePointerCapture(drag);}catch{}drag=null;}});
  notify();return {
    keys,
    gameInput(){if(editableTarget(doc.activeElement))return [];return [...keys].filter(code=>!camera.active||!cameraKeys.has(code)).map(name=>({name,value:1}));},
    disable(){clear();select.disabled=reset.disabled=true;},
    dispose(){if(dead)return;dead=true;clear();for(const remove of listeners)remove();panel.remove();if(oldTabIndex===null)canvas.removeAttribute('tabindex');else canvas.setAttribute('tabindex',oldTabIndex);camera.dispose();}
  };
}
