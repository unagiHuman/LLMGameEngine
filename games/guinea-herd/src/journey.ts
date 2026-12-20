// Presentation reads one committed snapshot. The same layout drives the size proofs.
export type Panel={x:number,y:number,w:number,h:number,r:number,bg:string,ink:string,size:number,text:string,alpha:number};
export const numbers=(n:number)=>Math.floor(n).toString().replace(/\B(?=(\d{3})+(?!\d))/g,',');
const names=['牧草地','大河','高い草原','大峡谷','ゴール'];
const plum='#292332',paper='#fff6df',gold='#ffca85',muted='#d6c9c3',mint='#adedd3';
const unit=(v:number)=>Math.min(1,Math.max(0,v));
const rank=(n:number)=>n>=70000?'伝説の大移動':n>=45000?'大移動':'小さな群れ';
const prompts=['','E を長押し　橋をつくる','橋がつながった！　E を離して渡る','対岸に到着！','中州に到着　もう一度 E を長押し',
  'もっと岸に近づこう　T で区間再開','中州を狙うか、もっと増やそう　T で再開','Space を長押し　球で坂を下る','T で区間の手前へ　数はそのまま'];
export type Preferences={best:number,music:boolean,sound:boolean,auto:boolean,gain:number,hidden:number,energy:number,beat:number,fx:number,fy:number};
export function layout(a:Float32Array,p:Preferences){
  const [n,t,z,,mode,air,, ,,,,page,age,pause,intro,section,since,hint,range,area,sheep,cows,seconds,water,fall,ready,,reward,at]=a;
  const boxes:Panel[]=[];
  let alpha=1;
  function box(x:number,y:number,w:number,h:number,bg:string,r=0,text='',size=0,ink=paper){
    boxes.push({x,y,w,h,bg,r,text,size,ink,alpha});
  }
  function text(x:number,y:number,w:number,h:number,str:string,size:number,ink=paper){
    box(x,y,w,h,'',0,str,size,ink);
  }
  function button(y:number,label:string){
    box(461,y,358,48,gold,24,label,19,plum);
  }
  function record(y:number){
    if(p.best)text(460,y,360,32,'自己最高　'+numbers(p.best)+' 匹',16,gold);
  }
  if(pause){
    box(393,182,494,356,plum,28);
    text(400,204,480,58,'ひと休み',34);
    text(400,267,480,34,'M　音楽 '+(p.music?'入':'切')+'　　 N　全音 '+(p.sound?'入':'切'),17,gold);
    text(400,306,480,34,'右ドラッグ　回転　　ホイール　距離',16);
    text(400,342,480,34,'C　自動回転 '+(p.auto?'入':'切')+'　　[ ]　感度 '+p.gain.toFixed(2),16);
    button(398,'Esc　再開する');
    text(400,465,480,38,'R　最初から',16,muted);
  }else if(page===0 || (page===1 && intro && t<.6)){
    alpha=page===0?1:1-unit(t/.6);
    // A family of three on the crest, built from the same rounded shapes as the counter.
    box(281,111,718,164,plum,32);
    for(const [x,y,r] of [[562,88,14],[612,72,20],[674,92,12]]){
      box(x,y,2.86*r,2*r,gold,r);
      box(x+r*1.32,y+.22*r,r*1.72,1.6*r,paper,r*.8);
      box(x+r*1.32,y+.1*r,.71*r,.75*r,'#ba6b44',r*.34);
      box(x+r*2.28,y+.67*r,.29*r,.29*r,plum,r*.14);
    }
    box(330,152,83,2,gold);box(867,152,83,2,gold);
    text(414,136,452,34,'THE GREAT GUINEA PIG MIGRATION',20,gold);
    text(292,165,696,91,'モルモットの大移動',60);
    box(438,548,404,p.best?120:78,plum,34);
    button(563,'WASD  /  矢印  /  Enter  で出発');
    record(618);
  }else if(page===4){
    box(390,228,500,264,plum,28);
    text(390,249,500,60,'もう一度',38);
    text(390,313,500,36,'残り '+numbers(n)+' 匹　・　2,000 匹未満',18,gold);
    text(390,351,500,34,water>fall?'岸の近くで E を長押ししよう':'坂から Space で勢いをつけよう',16);
    button(408,'R  /  Enter　最初から');
  }else if(page===3){
    const f=unit(age/1.2),score=Math.round(n*(1-(1-f)**3));
    box(372,79,536,562,plum,32);
    text(382,100,516,40,'新しい草原に到着',22,gold);
    text(382,143,516,98,numbers(score)+' 匹',67);
    alpha=unit((age-1.2)*4);record(240);alpha=1;
    box(424,290,432,1,'#72606a');
    alpha=unit((age-1.2)*4);
    const elapsed=Math.round(seconds*10)/10;
    const stats=[['食べた草',numbers(area)+' m²'],['羊',sheep+' 頭'],['牛',cows+' 頭'],
      ['時間',Math.floor(elapsed/60)+'分 '+(elapsed%60).toFixed(1)+'秒'],['流された数',numbers(water)+' 匹'],['落ちた数',numbers(fall)+' 匹']];
    stats.forEach(([k,v],i)=>{
      const x=410+154*(i%3),y=305+82*Math.floor(i/3);
      text(x,y,152,26,k,15,muted);text(x,y+24,152,36,v,20);
    });
    alpha=unit((age-1.85)*3);
    text(380,470,520,62,rank(n),32,mint);
    alpha=1;button(558,'R  /  Enter　もう一度');
  }else if(p.hidden<.5){
    const size=34+Math.round(8*Math.sin(Math.PI*unit((t-p.beat)*2.8)));
    box(24,24,258,72,plum,18,numbers(n)+' 匹',size);
    if(!p.music || !p.sound)box(1084,24,172,40,plum,15,p.sound?'M　音楽 切':'N　全音 切',16,gold);
    if(mode===2 || p.energy<8)box(24,102,162,37,plum,14,'球　'+p.energy.toFixed(1)+' 秒',17,gold);
    const steps=[99,-118,-158,-265,-459];
    let index=0;while(index<3 && z<steps[index+1])index++;
    const progress=118*(index+unit((steps[index]-z)/(steps[index]-steps[index+1])));
    box(345,24,590,66,plum,18);
    box(404,45,472,3,'#655865',1);
    box(404,45,Math.max(1,progress),3,gold,1);
    names.forEach((name,i)=>{
      const x=404+i*118;
      box(x-4,42,9,9,i*118<=progress?gold:'#978693',4);
      text(x-58,54,116,26,name,14,i===section?gold:muted);
    });
    box(396+progress,38,17,17,mint,8);
    if(t-since<2 && section>0 && page===1){
      alpha=unit((since+2-t)*4);
      box(530,107,220,47,plum,22,names[section],23,gold);alpha=1;
    }
    if(page===2)box(501,167,278,59,plum,26,'ゴール！',30,gold);
    const f=unit((t-at)/.78);
    if(f<1 && reward){
      // Cross under the route strip before rising into the counter.
      const x=p.fx*(1-f)**2+151*f*(2-f),y=p.fy*(1-f*f)+94*f*f;
      alpha=unit((y-114)/38);box(x-55,y-18,110,36,gold,18,'+'+numbers(reward),21,plum);alpha=1;
    }
    let line=prompts[hint];
    if(mode===0 && hint===1 && range<29)line='左の中州に近づいて E を長押し　橋をつくる';
    if(mode===1 && hint===1)line='左右で向きを調整　　届く長さ '+range.toFixed(1)+' m';
    if(mode===2 && !air && ready)line=ready>0?'そのまま縁を越えよう！':'加速して縁で Space を離そう';
    if(line && page===1)box(410,568,460,52,plum,24,line,19,ready>0?mint:gold);
    if(p.hidden===0){
      box(24,650,1096,46,plum,16);
      text(32,650,268,46,'WASD　移動　 E　橋　 Space　球',14,gold);
      text(300,650,506,46,'右ドラッグ　回転　 C　自動回転 '+(p.auto?'入':'切')+'　ホイール　距離　 [ ]　感度 '+p.gain.toFixed(2),14);
      text(806,650,304,46,'M　音楽　 N　音　 Esc　停止　 H　表示',14,gold);
    }
  }
  return boxes;
}

// Fixed design units, independent of DPI. Only dirty labels/coordinates touch the DOM.
export function overlay(){
  document.getElementById('hud')!.hidden=true;
  const nodes:HTMLDivElement[]=[];
  let cache:Panel[]=[],scale=0,left=0,top=0;
  return (boxes:Panel[])=>{
    const s=Math.min(innerWidth/1280,innerHeight/720),l=(innerWidth-1280*s)/2,t=(innerHeight-720*s)/2;
    if(s!==scale || left!==l || top!==t){cache=[];scale=s;left=l;top=t;}
    for(let i=0;i<boxes.length;i++){
      const b=boxes[i],old=cache[i];
      if(!nodes[i]){
        const div=document.createElement('div');
        const style=div.style;style.position='fixed';style.pointerEvents='none';style.textAlign='center';
        style.whiteSpace='nowrap';style.fontWeight='bold';
        document.body.appendChild(div);nodes.push(div);
      }
      const el=nodes[i],css=el.style;
      if(!old)el.hidden=false;
      if(b.text!==old?.text)el.textContent=b.text;
      if(b.x!==old?.x)css.left=Math.round(l+s*b.x)+'px';
      if(b.y!==old?.y)css.top=Math.round(t+s*b.y)+'px';
      if(b.w!==old?.w)css.width=Math.round(s*b.w)+'px';
      if(b.h!==old?.h)css.lineHeight=css.height=Math.round(s*b.h)+'px';
      if(b.r!==old?.r)css.borderRadius=Math.round(s*b.r)+'px';
      if(b.size!==old?.size)css.fontSize=Math.max(1,Math.round(s*b.size))+'px';
      if(b.ink!==old?.ink)css.color=b.ink;
      if(b.bg!==old?.bg)css.backgroundColor=b.bg||'transparent';
      if(b.alpha!==old?.alpha)css.opacity=String(b.alpha);
    }
    for(let i=boxes.length;i<cache.length;i++)nodes[i].hidden=true;
    cache=boxes;
  };
}
