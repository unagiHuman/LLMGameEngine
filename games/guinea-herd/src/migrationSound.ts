// All sources are generated once. Mix short stereo blocks so the same peak
// bound covers music, transients and ambience, including simultaneous hits.
const hz=48000, tau=2*Math.PI;
const clamp=(x:number)=>Math.max(0,Math.min(1,x));
type Hit={wave:Float32Array,pos:number,rate:number,left:number,right:number,call:boolean,music:boolean};
function instruments(){
  let seed=101;
  const noise=()=>((seed=Math.imul(seed,1664525)+1013904223|0)>>>0)/2147483648-1;
  const wave=(duration:number,f:(t:number,x:number)=>number)=>{
    const a=new Float32Array(Math.round(duration*hz));
    for(let i=0;i<a.length;i++)a[i]=f(i/hz,i/a.length)*clamp(i/90)*clamp((a.length-i)/200);
    return a;
  };
  function filtered(seconds:number,cut:number){
    let v=0;
    return wave(seconds,()=>{v+=cut*(noise()-v);return v/Math.sqrt(cut);});
  }
  const steps=Array.from({length:12},(_,i)=>wave(.032+.002*i,(t,x)=>
    Math.exp(-6*x)*(.51*Math.sin(tau*t*(350+16*i-170*x))+.31*noise()+.26*Math.sin(tau*t*175))));
  const wheek=wave(.26,(t,x)=>{
    const p=tau*(870*t+2420*t*t)+.48*Math.sin(103*t);
    return (.73*Math.sin(p)+.16*Math.sin(2*p)+.06*noise())*Math.sin(Math.PI*x)**1.7;
  });
  const wool=wave(.46,(t,x)=>noise()*.52*Math.sin(Math.PI*x)**2);
  const sheep=wave(.42,(t,x)=>{
    const p=tau*t*(324-105*x)+.65*Math.sin(96*t);
    return Math.sin(Math.PI*x)*(.6*Math.sin(p)+.2*Math.sin(3*p)+.22*Math.sin(4*p))*(.68+.29*Math.cos(77*t));
  });
  const bell=wave(.84,(t,x)=>Math.exp(-6*x)*(.54*Math.sin(tau*t*987)+.27*Math.sin(tau*t*1425)+.18*Math.sin(tau*t*2314)));
  const wood=wave(.27,(t,x)=>Math.exp(-7*x)*(.68*Math.sin(tau*t*659.25)+.2*Math.sin(tau*t*1640)+.14*noise()*Math.exp(-25*x)));
  const drum=wave(.14,(t,x)=>Math.exp(-7*x)*(.24*noise()+.68*Math.sin(tau*t*(624-202*x))));
  const bite=wave(.074,(t,x)=>noise()*Math.exp(-5*x)*(.52+.46*Math.cos(560*t)));
  const rope=wave(.41,(t,x)=>Math.sin(Math.PI*x)*(.25*noise()+.44*Math.sin(tau*t*(227+218*x)+1.2*Math.sin(193*t))));
  const thud=wave(.72,(t,x)=>Math.exp(-6*x)*(.82*Math.sin(tau*t*(92-56*x))+.15*noise()*Math.exp(-12*x)));
  const rubble=wave(.22,(t,x)=>Math.exp(-7*x)*(.68*noise()+.33*Math.sin(tau*t*(162-98*x))));
  return {steps,wheek,wool,sheep,bell,wood,drum,bite,rope,thud,rubble,wind:filtered(4,.016),rapid:filtered(3,.27),
    rumble:filtered(2,.007),roll:wave(1,t=>.56*Math.sin(tau*t*54+.46*Math.sin(tau*t*7))+.14*Math.sin(tau*t*108)+.05*noise())};
}

export function migrationMix(){
  const s=instruments(),hits:Hit[]=[];
  let rand=277,frame=0,beat=0,voiceAt=0,biteAt=0,ropeAt=0,roll=0;
  let air=0,flow=0,mass=0,weight=0,rolling=0,wind=0;
  let old=new Float32Array(31),first=true;
  function random(){return ((rand=Math.imul(rand,1664525)+1013904223|0)>>>0)/4294967296;}
  function play(wave:Float32Array,gain:number,pan=0,rate=1,delay=0,music=false){
    if(hits.length>=64)return;
    hits.push({wave,pos:-Math.round(hz*delay),rate,left:gain*Math.sqrt(1-pan),right:gain*Math.sqrt(1+pan),call:wave===s.wheek,music});
  }
  function voices(n:number){
    let busy=0;for(const h of hits)if(h.call)busy++;
    for(let i=0;i<Math.min(6-busy,n);i++)play(s.wheek,n>1?.043:.058,(random()>.5?1:-1)*(.57+.24*random()),.74+random()*.62,i*.068);
    voiceAt=frame+hz*(3+random()*5);
  }
  function observe(a:Float32Array){
    const [n,t,,speed,mode,flying,latch,burst,,,,page,,pause,,,,,,area,sheep,cows,,,,ready,walls,,,feet,prev]=a;
    if(pause)return;
    if(first || page===0 && old[11]!==0){
      hits.length=0;old.set(a);first=false;voiceAt=frame+hz*1.15;beat=0;
    }
    if(page===1 && old[11]===0 || speed>.5 && old[3]<=.5 && old[11]===1 && !mode && !burst)voices(3);
    if(latch && !old[6] && mode===1)voices(4);
    if(page===2 && old[11]!==2){voices(6);for(let i=0;i<4;i++)play(s.wood,.14,0,[1,1.25,1.5,2][i],.14*i);}
    if(old[5] && !flying && burst){play(s.thud,.57);voices(4);}
    if(ready!==old[25] && ready)play(ready>0?s.bell:s.wood,.13,0,ready>0?1.25:.61);
    if(walls>old[26]){
      play(s.thud,.39);
      for(let i=0;i<16;i++)play(s.rubble,.19,random()-.5,.55+random(),random()*.67);
    }
    if(sheep>old[20]){play(s.sheep,.105,-.18,.9+.26*random());play(s.wool,.12,.22,1,.13);}
    if(cows>old[21])play(s.bell,.17,.12,.83+random()*.18);
    if(area>old[19] && frame>biteAt){play(s.bite,.09,random()-.5,.84+random()*.48);biteAt=frame+hz*.086;}
    if(mode===1 && frame>ropeAt){play(s.rope,.061,random()-.5,.65+.45*random());ropeAt=frame+hz*(.29+.2*random());}
    if(!flying && frame>=voiceAt && page<3)voices(1);
    if(mode===0 && page<=2 && t>old[1]){
      const step=(mask:number)=>{
        for(let i=0;i<24;i++)if(mask&(1<<i))play(s.steps[i%12],.035+.025*n/100000,(i%7-3)*.18,.9+.2*random(),random()*.009);
      };
      if(t-old[1]>.024)step(prev);step(feet);
    }
    old.set(a);
  }
  const walk=[0,7,4,9,7,2,4,7],bridge=[0,3,7,10,7,3,5,7],ball=[0,7,12,9,7,9,4,2];
  function render(a:Float32Array,l:Float32Array,r:Float32Array,music=true){
    l.fill(0);r.fill(0);
    const [n,,z,speed,mode,flying,,,,,,page,,pause]=a;
    if(pause)return;
    const weightGoal=clamp((n-15000)/85000),stride=page===1 || page===2?clamp(speed/7):0;
    const river=clamp((49-Math.abs(z+144))/34),breeze=flying?.147:.021;
    if(frame>=beat){
      const k=Math.floor(beat/(hz*.2))%16;
      beat=(Math.floor(frame/(hz*.2))+1)*hz*.2;
      const phrase=mode===1?bridge:mode===2?ball:walk;
      if(music && !flying && page<3){
        if(k%4===0 || mode===2 && k%2===0)play(s.drum,.054,.18,mode===2?1.15:.8,0,true);
        if(k%4===2 || n>=40000 && k%4===0)play(s.wood,.067,-.26,2**(phrase[k>>1]/12),0,true);
        if(n>=60000 && k%4===3)play(s.wood,.046,.37,2**(phrase[k>>1]/12)*1.5,0,true);
        if(n>=80000 && k%2)play(s.bite,.041,-.25,1.43,0,true);
      }
    }
    for(let j=hits.length-1;j>=0;j--){
      const h=hits[j],len=h.wave.length;
      if(h.music && (!music || flying)){hits.splice(j,1);continue;}
      for(let i=0;i<l.length;i++){
        if(h.pos<0){h.pos++;continue;}
        if(h.pos>=len)break;
        const v=h.wave[h.pos|0];l[i]+=v*h.left;r[i]+=v*h.right;h.pos+=h.rate;
      }
      if(h.pos>=len)hits.splice(j,1);
    }
    for(let i=0;i<l.length;i++,frame++){
      wind+=(breeze-wind)*.00041;flow+=(river-flow)*.00045;
      weight+=(weightGoal-weight)*.00038;
      mass+=((mode===0?stride:0)-mass)*.0013;
      rolling+=((mode===2 && !flying?stride:0)-rolling)*.001;
      air+=(flying?1-air:-air)*.001;
      const bass=s.rumble[frame%s.rumble.length]*mass*(.063+.153*weight);
      const current=s.rapid[frame%s.rapid.length]*flow*.117;
      roll+=.58+.055*speed;if(roll>=hz)roll-=hz;
      const ground=bass+s.roll[roll|0]*rolling*.17;
      const w=s.wind[frame%s.wind.length]*wind;
      const bed=ground+w+current;
      const side=(s.wind[(frame+2400)%s.wind.length]*wind+s.rapid[(frame+720)%s.rapid.length]*flow*.1)*.37;
      l[i]=.86*Math.tanh(1.34*(bed+side+l[i]*(1-.94*air)));
      r[i]=.86*Math.tanh(1.34*(bed-side+r[i]*(1-.94*air)));
    }
  }
  return {observe,render};
}

export function soundtrack(){
  const ctx=new AudioContext(),bus=ctx.createGain(),mix=migrationMix();
  bus.connect(ctx.destination);
  let next=0,stopped=false;
  const buffers=Array.from({length:10},()=>ctx.createBuffer(2,1024,hz));
  let cursor=0;
  return (a:Float32Array,music:boolean,on:boolean)=>{
    const mute=!on || !!a[13];
    if(stopped!==mute){bus.gain.value=mute?0:1;stopped=mute;}
    if(mute)return;
    mix.observe(a);
    const now=ctx.currentTime;
    if(next<now)next=now+.006;
    while(next<now+.042){
      const buf=buffers[cursor++%buffers.length];
      mix.render(a,buf.getChannelData(0),buf.getChannelData(1),music);
      const src=ctx.createBufferSource();src.buffer=buf;src.connect(bus);src.start(next);
      next+=buf.length/hz;
    }
  };
}
