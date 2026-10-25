const phases=[['data','データを読み込み中'],['graphics','描画を準備中'],['game','ゲームを起動中']];
// Fixed phase weights prevent newly discovered GPU jobs from making the percentage go backwards.
// These estimate completed work, not download bytes, remaining seconds or driver compiler internals.
const work=[
  ['data-profile','data',5],['data-manifest','data',5],['data-scene','data',5],['data-validated','data',5],
  ['adapter','graphics',3],['host-shaders','graphics',10],['host-pipelines','graphics',4],['host-ready','graphics',2],['scene-data','graphics',3],
  ['owner-builtins','graphics',3],['owner-gbuffer','graphics',6],['owner-layers','graphics',5],['owner-shadows','graphics',5],['owner-materials','graphics',7],['owner-passes','graphics',14],['scene-ready','graphics',3],
  ['game-script','game',3],['game-runtime','game',5],['game-host','game',2],['game-first-frame','game',5]
];

/** Percentages advance only for successful operations; final reveal requires the accepted game frame. */
export class StartupUi{
  constructor(){
    this.panel=document.querySelector('#startup');this.title=document.querySelector('#startup-title');this.message=document.querySelector('#startup-message');this.progress=document.querySelector('#startup-progress');
    this.steps=document.querySelector('#startup-steps');this.error=document.querySelector('#startup-error');this.detail=document.querySelector('#startup-error-detail');this.status=document.querySelector('#status');
    this.started=performance.now();this.amounts=new Map(work.map(([name])=>[name,0]));this.percent=document.querySelector('#startup-percent');this.remaining=document.querySelector('#startup-remaining');this.products=document.querySelector('#startup-products');
    this.state={state:'loading',phase:'data',percentage:0,remainingPercentage:100,estimation:'weighted completed startup operations; not remaining time',products:{modules:0,pipelines:0}};this.paint();
    document.querySelector('#startup-retry').onclick=()=>location.reload();
    this.timer=setInterval(()=>{const seconds=Math.floor((performance.now()-this.started)/1000);document.querySelector('#startup-time').textContent=`経過 ${Math.floor(seconds/60)}:${String(seconds%60).padStart(2,'0')}`;},1000);
  }
  bind(report){this.report=report;report.startup=this.state;}
  paint(){
    const value=Math.min(99,Math.floor(work.reduce((sum,[name,,weight])=>sum+weight*this.amounts.get(name),0)));
    this.state.percentage=Math.max(this.state.percentage,value);this.state.remainingPercentage=100-this.state.percentage;
    this.progress.max=100;this.progress.value=this.state.percentage;this.progress.setAttribute('aria-valuetext',`読み込み ${this.state.percentage}%、残り ${this.state.remainingPercentage}%（目安）`);
    this.percent.textContent=`${this.state.percentage}%`;this.remaining.textContent=`残り ${this.state.remainingPercentage}%`;
  }
  work(name){
    if(this.state.state!=='loading')return;if(!this.amounts.has(name))throw new Error('STARTUP_WORK');this.amounts.set(name,1);this.paint();
  }
  preparation(event){
    if(this.state.state!=='loading')return;
    if(event.type==='work'&&this.amounts.has(event.name))this.work(event.name);
    if(event.type==='stage'&&event.status==='complete'&&this.amounts.has(event.name))this.work(event.name);
    if(event.type==='units'&&this.amounts.has(event.name)&&Number.isInteger(event.completed)&&Number.isInteger(event.total)&&event.completed>=0&&event.total>=event.completed){
      const fraction=event.total?event.completed/event.total:1;this.amounts.set(event.name,Math.max(this.amounts.get(event.name),fraction));this.paint();
    }
    if(event.modules&&event.pipelines){this.state.products={modules:event.modules.completed,pipelines:event.pipelines.completed};this.products.hidden=false;this.products.textContent=`シェーダー ${event.modules.completed}件・パイプライン ${event.pipelines.completed}件を準備済み`;}
  }
  phase(phase){
    if(this.state.state!=='loading')return;const index=phases.findIndex(([name])=>name===phase);if(index<0)throw new Error('STARTUP_PHASE');
    if(index<phases.findIndex(([name])=>name===this.state.phase))throw new Error('STARTUP_PHASE_ORDER');
    for(const [name,workPhase] of work)if(phases.findIndex(([name])=>name===workPhase)<index)this.amounts.set(name,1);this.paint();
    this.state.phase=phase;this.title.textContent=phases[index][1];this.status.textContent=phases[index][1];
    for(const item of this.steps.children){const itemIndex=phases.findIndex(([name])=>name===item.dataset.phase);item.dataset.state=itemIndex<index?'complete':itemIndex===index?'current':'pending';if(itemIndex===index)item.setAttribute('aria-current','step');else item.removeAttribute('aria-current');}
  }
  complete(){
    if(this.state.state!=='loading')return;clearInterval(this.timer);this.state.state='complete';this.state.phase='ready';
    this.state.percentage=100;this.state.remainingPercentage=0;this.percent.textContent='100%';this.remaining.textContent='残り 0%';
    const canvas=document.querySelector('canvas');canvas.setAttribute('aria-busy','false');canvas.removeAttribute('aria-hidden');
    this.title.textContent='ゲームを開始しました';this.progress.max=100;this.progress.value=100;this.progress.setAttribute('aria-valuetext','読み込み 100%、残り 0%');this.status.textContent='プレイ中';this.panel.dataset.state='complete';this.panel.hidden=true;
  }
  fail(error){
    clearInterval(this.timer);const message=String(error?.message||error);this.state.state='failed';this.state.error=message;
    if(this.report){this.report.status='failed';this.report.errors??=[];if(this.report.errors.at(-1)!==message)this.report.errors.push(message);}
    document.querySelector('canvas').setAttribute('aria-busy','false');this.panel.hidden=false;this.panel.dataset.state='failed';this.title.textContent='ゲームを起動できませんでした';
    this.message.textContent=/WebGPU is unavailable|No WebGPU adapter/.test(message)?'このブラウザではゲームを表示できません。WebGPUに対応したブラウザで開いてください。':'準備中に問題が発生しました。もう一度お試しください。';
    this.title.parentElement.setAttribute('role','alert');this.progress.hidden=true;document.querySelector('#startup-percentages').hidden=true;this.products.hidden=true;this.steps.hidden=true;document.querySelector('#startup-time').hidden=true;this.error.hidden=false;this.detail.textContent=message;this.status.textContent='起動できませんでした';
  }
}

export const startupUi=globalThis.engineStartupUi=new StartupUi();
