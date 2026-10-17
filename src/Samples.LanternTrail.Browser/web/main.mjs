import {WebGpuAuthoringRenderer,loadAuthoringManifest} from './webgpu-authoring.mjs';
const $=id=>document.getElementById(id),canvas=$('view');
const report={status:'initializing',profile:'lantern-trail-paged-v1',runtime:'NativeAOT-LLVM',checks:[],disabledFeatures:['directional-shadow','bloom','fxaa']};
for(const b of document.querySelectorAll('button'))b.disabled=true;
const renderer=new WebGpuAuthoringRenderer(canvas,report),reference=await(await fetch('coreclr.json')).json();
let m,manifest,paused=false,previewing=false,accepted=0,shown=0,stopped=false,serial=Promise.resolve(),last=0,accumulator=0;
const held=new Set();const storageKey='lantern-trail-'+reference.sourceHash;
const showReport=()=>{ $('report').textContent=JSON.stringify(report,null,2);const a=$('download');if(a.href)URL.revokeObjectURL(a.href);a.href=URL.createObjectURL(new Blob([$('report').textContent],{type:'application/json'}));a.download='lantern-trail-web-report.json';a.hidden=false;};
const fail=e=>{report.status='failed';report.failure=String(e.stack||e);$('error').textContent=report.failure;paused=true;showReport();};
const queue=fn=>{const next=serial.then(fn);serial=next.catch(fail);return next;};
const check=(name,ok)=>{report.checks.push({name,passed:!!ok});if(!ok)throw new Error('CHECK_FAILED: '+name);};
const query=name=>{const p=m[name]();if(!p)throw new Error(m.UTF8ToString(m._trail_error()));return m.UTF8ToString(p);};
const call=(name,...args)=>{if(m[name](...args)!==1)throw new Error(query('_trail_error'));};
function text(name,value){const data=new TextEncoder().encode(value),p=m._trail_alloc(data.length+1);if(!p)throw new Error('WASM allocation failed');m.HEAPU8.set(data,p);try{call(name,p,data.length);}finally{m._trail_free(p);}}
function state(){return JSON.parse(query('_trail_state'));}
function refresh(){const s=state();$('progress').textContent=s.won?'CLEAR!':`灯り ${s.count} / 3${s.open?' · 門が開いた！':''}`;$('state').textContent=previewing?'見た目をプレビュー中':paused?'一時停止':'プレイ中';$('pause').textContent=paused?'再開':'一時停止';report.game=s;report.playbackState=previewing?'previewing':paused?'paused':'running';}
async function draw(){await renderer.drawPages(JSON.parse(query('_trail_frame')));refresh();}
async function look(n){call('_trail_look',n);shown=n;renderer.setUniform('look','tint',n?[.78,.95,1.15,1]:[1.06,1.02,.95,1]);await draw();}
async function reset(){text('_trail_init',reference.sourceHash);accepted=shown=0;previewing=false;paused=false;held.clear();accumulator=0;await look(0);}
try{
 m=await globalThis.createLanternTrail({locateFile:p=>new URL('runtime/'+p,document.baseURI).href});text('_trail_init',reference.sourceHash);
 await renderer.initialize();const url=new URL('plan/authoring.manifest.json',document.baseURI);manifest=await loadAuthoringManifest(url);
 await renderer.applyScene(await(await fetch('scene.json')).json(),manifest,url);await draw();report.status='ready';for(const b of document.querySelectorAll('button'))b.disabled=false;
}catch(e){fail(e);stopped=true;await renderer.dispose();showReport();}
$('pause').onclick=()=>queue(async()=>{paused=!paused;refresh();});
$('reset').onclick=()=>queue(reset);
$('day').onclick=()=>queue(async()=>{previewing=true;await look(0);});$('night').onclick=()=>queue(async()=>{previewing=true;await look(1);});
$('accept').onclick=()=>queue(async()=>{accepted=shown;previewing=false;refresh();});$('revert').onclick=()=>queue(async()=>{await look(accepted);previewing=false;refresh();});
$('save').onclick=()=>queue(async()=>{localStorage.setItem(storageKey,query('_trail_save'));$('state').textContent='保存しました';});
$('load').onclick=()=>queue(async()=>{const save=localStorage.getItem(storageKey);if(save){text('_trail_restore',save);paused=true;await draw();}});
$('close').onclick=()=>queue(async()=>{call('_trail_camera',1);await draw();});$('overview').onclick=()=>queue(async()=>{call('_trail_camera',0);await draw();});
$('capture').onclick=()=>queue(async()=>{paused=true;await draw();const a=$('image');a.href=canvas.toDataURL('image/png');a.download=`lantern-trail-${state().tick}.png`;a.hidden=false;});
addEventListener('keydown',e=>{if(['Space','Enter','Backspace','ArrowUp','ArrowDown','ArrowLeft','ArrowRight'].includes(e.code))e.preventDefault();held.add(e.code);if(e.repeat)return;if(e.code==='Space')$('pause').click();if(e.code==='Digit1')$('day').click();if(e.code==='Digit2')$('night').click();if(e.code==='Enter')$('accept').click();if(e.code==='Backspace')$('revert').click();});
addEventListener('keyup',e=>held.delete(e.code));
addEventListener('blur',()=>{held.clear();paused=true;});document.addEventListener('visibilitychange',()=>{if(document.hidden){held.clear();paused=true;}});
for(const b of document.querySelectorAll('[data-key]')){b.onpointerdown=e=>{b.setPointerCapture(e.pointerId);held.add(b.dataset.key);};b.onpointerup=b.onpointercancel=()=>held.delete(b.dataset.key);}
async function animation(now){if(stopped)return;try{await queue(async()=>{const dt=last?Math.min((now-last)/1000,.125):0;last=now;accumulator+=dt;let count=0;while(accumulator>=1/64&&count++<8){accumulator-=1/64;if(!paused&&!previewing)call('_trail_tick',+(held.has('KeyD')||held.has('ArrowRight'))-+(held.has('KeyA')||held.has('ArrowLeft')),+(held.has('KeyW')||held.has('ArrowUp'))-+(held.has('KeyS')||held.has('ArrowDown')),+(held.has('ShiftLeft')||held.has('ShiftRight')));}if(accumulator>=1/64)accumulator=0;await draw();});}catch{}if(!stopped)requestAnimationFrame(animation);}
if(!stopped)requestAnimationFrame(animation);
$('verify').onclick=()=>queue(async()=>{
 paused=true;previewing=false;report.status='verifying';report.checks=[];
 try{
  await reset();paused=true;
  check('native-initial-state',JSON.stringify(state())===JSON.stringify(JSON.parse(reference.initial)));
  check('native-initial-save',query('_trail_save')===reference.initialSave);
  for(let i=0;i<100;i++)call('_trail_tick',0,1,0);await draw();check('closed-gate-blocks-exit',!state().open&&!state().won&&state().z<=2600);
  await reset();paused=true;
  const frames=JSON.parse(query('_trail_frame'));check('all-scene-instances-paged',frames.length<=4&&frames.reduce((n,p)=>n+p.instances.length,0)>32);
  let rejected=false;try{await renderer.draw({...frames[0],instances:frames.flatMap(p=>p.instances)});}catch(e){rejected=String(e).includes('WEBGPU_AUTHORING_FRAME');}check('old-single-frame-limit-retained',rejected);
  rejected=false;try{await renderer.drawPages(Array(5).fill(frames[0]));}catch(e){rejected=String(e).includes('WEBGPU_PAGE_CONTRACT');}check('page-count-limit-retained',rejected);
  rejected=false;try{await renderer.drawPages([frames[0],frames[0]]);}catch(e){rejected=String(e).includes('WEBGPU_PAGE_OBJECT_ID');}check('duplicate-page-object-rejected',rejected);
  const wrongCamera=structuredClone(frames[1]);wrongCamera.uniform[0]+=.1;
  rejected=false;try{await renderer.drawPages([frames[0],wrongCamera]);}catch(e){rejected=String(e).includes('WEBGPU_PAGE_CAMERA');}check('mixed-page-camera-rejected',rejected);
  for(const input of reference.trace){call('_trail_tick',input.x,input.z,+input.dash);await draw();}
  check('collect-gate-and-victory',state().won&&state().count===3&&state().open);
  check('same-coreclr-state',JSON.stringify(state())===JSON.stringify(JSON.parse(reference.final)));
  const save=query('_trail_save');check('same-coreclr-save',save===reference.save);localStorage.setItem(storageKey,save);
  let invalid=false;try{text('_trail_restore','invalid-save');}catch{invalid=true;}check('invalid-save-retains-old-game',invalid&&query('_trail_save')===save);
  await look(1);await look(0);check('appearance-does-not-change-game',query('_trail_save')===save);
  text('_trail_restore',reference.initialSave);await draw();check('restore-rebuilds-collected-objects',state().count===0);
  text('_trail_restore',localStorage.getItem(storageKey));await draw();check('browser-save-restore',state().won);
  check('normal-image-readback-zero',report.normalPixelReadbacks===0);check('gpu-errors-zero',report.errors.length===0);check('wgsl-modules-valid',report.shaders.every(s=>s.errors.length===0));
  report.status='passed';report.instanceCount=frames.reduce((n,p)=>n+p.instances.length,0);report.pages=frames.length;
 }catch(e){fail(e);}finally{paused=true;showReport();}
});
$('inspect').onclick=()=>queue(async()=>{refresh();showReport();});
$('dispose').onclick=()=>queue(async()=>{paused=true;stopped=true;await renderer.dispose();call('_trail_dispose');report.disposed=true;report.status=report.status==='failed'?'failed':'disposed';showReport();for(const b of document.querySelectorAll('button'))b.disabled=true;$('state').textContent='終了しました。再読み込みで再開できます。';});
