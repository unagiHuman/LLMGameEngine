// Optional game-owned trial UI. The shared host forwards commands; all rules remain in C#.
export class TrialPanel {
 constructor(root,send,exportRecord){
  this.root=root;this.send=send;this.exportRecord=exportRecord;this.signature='';
  const el=(tag,text,parent=root)=>{const e=document.createElement(tag);if(text)e.textContent=text;parent.append(e);return e;};
  this.feedback=el('p','');this.feedback.id='trial-feedback';this.feedback.setAttribute('aria-live','polite');
  const actions=el('nav');
  const button=(text,action,parent=actions)=>{const b=el('button',text,parent);b.type='button';b.onclick=action;return b;};
  this.retire=button('引き上げて釣果を見る',()=>send('retire'));this.retire.id='retire';
  this.next=button('別の配置で再挑戦',()=>send('next-layout'));this.next.id='next-layout';
  this.summary=el('p','');this.summary.id='trial-summary';
  this.rows=el('ul','');this.rows.id='catch-records';
  const details=el('details');el('summary','比較試遊と振り返り',details);
  el('p','各A/Bは一項目だけを変えます。まず継続捕獲を試し、手掛かり、個体別釣果の順に比較します。結果の多さだけで面白さを判定しません。',details);
  const field=(label,element,id)=>{const l=el('label',label,details);element.id=id;l.htmlFor=id;l.append(element);return element;};
  this.profile=field('比較する条件 ',document.createElement('select'),'trial-profile');
  for(const [value,label] of [['loop-a','1A：一匹の節目で終了'],['loop-b','1B：三匹を続けて狙う'],['cues-a','2A：餌の見やすさ・標準'],['cues-b','2B：餌の見やすさ・調整'],['record-a','3A：釣果は合計のみ'],['record-b','3B：個体別の釣果']]){
   const option=document.createElement('option');option.value=value;option.textContent=label;this.profile.append(option);
  }
  this.layout=field('配置 ',document.createElement('select'),'trial-layout');
  for(let i=0;i<8;i++){const o=document.createElement('option');o.value=String(i);o.textContent=String(i+1);this.layout.append(o);}
  button('この条件で始める',()=>send('trial',{profile:this.profile.value,layout:Number(this.layout.value)}),details).id='start-trial';
  button('同じ条件でもう一度',()=>send('restart'),details).id='restart-trial';
  el('p','A/Bの順番を人ごとに入れ替え、未成功・途中終了も残してください。空欄は未回答です。',details);
  this.notes={};
  for(const [id,label] of [['participant','参加者の仮名（任意）'],['noticed','何を見て狙いを変えましたか？'],['changed','外した後に何を変えようと思いましたか？'],['next','もう一度なら何を試しますか？']]){
   const input=document.createElement(id==='participant'?'input':'textarea');input.maxLength=500;
   this.notes[id]=field(label,input,'trial-note-'+id);
  }
  button('回答を記録',()=>send('notes',Object.fromEntries(Object.entries(this.notes).map(([k,e])=>[k,e.value]))),details).id='record-notes';
  button('試遊記録を保存',()=>exportRecord(),details).id='export-trial';
 }
 update(state){
  this.root.hidden=!state.trialProfile;if(this.root.hidden)return;
  this.feedback.textContent=state.feedback??'';this.retire.disabled=state.ended||state.phase!==0;
  this.next.disabled=state.phase!==0;
  this.summary.textContent=state.ended?`今回の釣果：${state.count}匹。${state.endReason==='milestone'?'一匹目の節目です。':state.endReason==='all-caught'?'三匹を引き上げました。':''} 別の配置でも流れと居場所の関係を試そう。`:'';
  const recordRows=state.individualRecords?[...(state.catchRows??[]),...(state.attempts??[]).flatMap(a=>(a.catches??[]).map(c=>({...c,earlier:true})))]:[];
  const signature=JSON.stringify(recordRows);
  if(signature!==this.signature){this.signature=signature;this.rows.replaceChildren();for(const c of recordRows){const li=document.createElement('li');li.textContent=`${c.earlier?"前の釣果：":""}${c.feature} · ${(c.lengthMm/10).toFixed(0)}cm`;this.rows.append(li);}}
  const condition=state.trialProfile+':'+state.layout;
  if(condition!==this.condition){this.condition=condition;this.profile.value=state.trialProfile;this.layout.value=String(state.layout);for(const [k,e] of Object.entries(this.notes))e.value=state.notes?.[k]??'';}
 }
}
