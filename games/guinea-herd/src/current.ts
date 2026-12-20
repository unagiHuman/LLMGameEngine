// The host sends the same half-metre samples used by swimming runners.
const [stones,source]=(globalThis.riverData||';').split(';');
export const rocks=stones.split('|').filter(Boolean).map(s=>s.split(',').map(Number));
export const samples=new Float32Array(241*57*5);
for(let i=0;i<samples.length;i++)samples[i]=(source.charCodeAt(i)-1024)/(i%5<2?128:256);
export const bankEdge=(x:number,z:number)=>z===-130 || z===-158?
  .33*Math.sin(.42*x+z)+.23*Math.cos(.98*x-z)+.12*Math.sin(1.74*x):0;
export const halfWidth=(x:number)=>{
  const t=Math.max(0,Math.min(1,(x+25)/14));
  return 3.2*Math.sqrt(Math.min(1,5*t))*(1-t**3.25);
};
export function waterAt(x:number,z:number,c:number){
  const i=Math.max(0,Math.min(239.999,(x+60)*2)),j=Math.max(0,Math.min(55.999,(z+158)*2));
  const o=5*((i|0)+241*(j|0))+c,u=i-(i|0),v=j-(j|0);
  return (1-v)*((1-u)*samples[o]+u*samples[o+5])+v*((1-u)*samples[o+1205]+u*samples[o+1210]);
}
export function flotsam(){
  const x=new Float32Array(108),z=x.slice(),distance=x.slice(),seconds=x.slice();
  let last=-1;
  function spawn(i:number,t:number){
    x[i]=-59+114*((i*.618034+.183*t)%1);z[i]=-157.68+27.36*((.41421*i+.027*t)%1);
    if(i%3===1 && i<34){
      x[i]=-29+.47*i;z[i]=-132-(i%7)*.71;
    }
    if(i%3===0){
      const r=rocks[(i/3)%rocks.length];
      x[i]=r[0]+1.65*r[2];z[i]=r[1]+.47*r[2];
    }
    if(Math.abs(z[i]+143)<halfWidth(x[i]))z[i]-=4;
  }
  return {x,z,distance,seconds,move(t:number){
    if(last<0 || t<last || t-last>2){
      for(let i=0;i<x.length;i++)spawn(i,0);
      last=Math.max(0,t-1);
    }
    const steps=Math.ceil((t-last)*64);
    for(let j=0;j<steps;j++){
      const dt=(t-last)/steps;
      for(let i=0;i<x.length;i++){
        const u=waterAt(x[i],z[i],0),v=waterAt(x[i],z[i],1);
        x[i]+=u*dt;z[i]+=v*dt;
        distance[i]+=Math.hypot(u,v)*dt;seconds[i]+=dt;
        if(x[i]>59.9 || x[i]<-59.9 || z[i]<-157.97 || z[i]>-130.03 || Math.abs(z[i]+143)<halfWidth(x[i])){
          spawn(i,Math.floor(t));distance[i]=seconds[i]=0;
        }
      }
    }
    last=t;
  }};
}
