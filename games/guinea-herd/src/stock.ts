import * as T from 'three';
import {instances} from './range.ts';
import type {View} from './range.ts';
import {noise} from './canyon.ts';

type Timer={value:number};
// Local +Z is the muzzle. The hinge follows the shoulder when grazing.
// Joint 0 is the barrel, 1 the neck, 2..5 the legs, 6 the tail.
function animal(scene:T.Scene,cow:boolean,close:boolean,clock:Timer){
  const pos:number[]=[],joint:number[]=[],norm:number[]=[],tri:number[]=[];
  const g=new T.InstancedBufferGeometry();
  const rounded=(v:number)=>Math.sign(v)*Math.pow(Math.abs(v),.72);
  function oval(x:number,y:number,z:number,w:number,h:number,l:number,part:number,pelt:number,angle=0,roll=0,detail=1){
    const slices=close?Math.round(10*detail):5,rings=close?Math.round(7*detail):3;
    const ca=Math.cos(angle),sa=Math.sin(angle),cr=Math.cos(roll),sr=Math.sin(roll);
    for(let j=0;j<=rings;j++)for(let k=0;k<slices;k++){
      const t=j*Math.PI/rings,a=k*Math.PI*2/slices;
      let u=Math.sin(t)*Math.cos(a),v=Math.cos(t),d=Math.sin(t)*Math.sin(a);
      if(part===0 && detail>1.5){
        u=rounded(u);v=rounded(v);d=rounded(d);
      }
      const f=pelt===0 && !cow?1+.034*Math.sin(k*78.4+j*14.65)*Math.sin(t):1;
      const by=h*v*ca+l*d*sa,bz=l*d*ca-h*v*sa;
      const ny=v/h*ca+d/l*sa,nz=d/l*ca-v/h*sa;
      const i=pos.length/3,b=i+(k+1)%slices-k;
      pos.push(x+f*(w*u*cr-by*sr),y+f*(by*cr+w*u*sr),z+f*bz);
      norm.push(u/w*cr-ny*sr,ny*cr+u/w*sr,nz);joint.push(part,pelt);
      if(j){if(j>1)tri.push(i-slices,i,b-slices);if(j<rings)tri.push(i,b,b-slices);}
    }
  }
  const hide=cow?1:0;
  oval(0,.625,-.081,.226,cow?.279:.268,.509,0,hide,0,0,1.55);
  oval(0,.628,-.37,.21,.256,.238,0,hide);
  oval(0,.668,.264,.201,.219,.227,0,hide,.57);
  oval(0,.766,.362,.157,.18,.239,1,hide,.78);
  oval(0,.864,.513,.133,.155,.185,1,2,-.52,0,1.28);
  oval(0,.79,.625,.108,.094,.142,1,2,-.58);
  oval(0,.745,.723,.087,.056,.055,1,cow?3:4,-.49);
  if(cow){
    oval(0,.436,.01,.192,.091,.364,0,2);
    oval(0,.609,.359,.156,.067,.097,1,5);
    oval(0,.526,.37,.052,.059,.052,1,6);
    oval(0,.391,-.625,.019,.331,.019,6,1);
    oval(0,.154,-.63,.033,.093,.038,6,4);
  }else oval(0,.587,-.564,.073,.135,.069,6,0);
  for(const s of [-1,1]){
    oval(s*.15,.933,.448,.123,.036,.054,1,2,0,-.32*s);
    oval(s*.126,.878,.561,.022,.025,.027,1,4);
    if(close){
      oval(s*.143,.887,.565,.006,.006,.006,1,7,0,0,.65);
      oval(s*.042,.759,.768,.014,.012,.01,1,4,0,0,.65);
      oval(s*.189,.933,.49,.069,.018,.012,1,3,0,-.34*s);
      if(cow){
        oval(s*.154,1.002,.527,.123,.031,.031,1,8,0,-.14*s);
        oval(s*.258,.947,.527,.019,.067,.02,1,8,0,.29*s);
      }
    }
    for(const front of [false,true]){
      const joint=(s===1?2:3)+(front?2:0),x=s*.124,z=front?.234:-.367;
      oval(x,.485,z,.079,.22,front?.079:.126,joint,hide,front?.14:-.22);
      oval(x,.248,z-.023,.045,.182,.049,joint,cow?1:2,front?-.15:.18);
      oval(x,.065,z,.043,.07,.055,joint,2,.22);
      oval(x,.032,z+.014,.044,.032,.06,joint,4);
    }
  }
  if(!cow && close){
    for(let i=0;i<80;i++){
      const t=i*2.4,z=(i+.5)/80*1.02-.57,s=Math.sqrt(Math.max(0,1-((z+.09)/.55)**2));
      oval(.182*s*Math.cos(t),.625+.219*s*Math.sin(t),z,.055,.06,.078,0,0,0,0,.57);
    }
  }
  g.setAttribute('position',new T.Float32BufferAttribute(pos,3));g.setAttribute('normal',new T.Float32BufferAttribute(norm,3));
  g.setAttribute('joint',new T.Float32BufferAttribute(joint,2));g.setIndex(tri);
  return instances(scene,g,new T.ShaderMaterial({
    side:T.DoubleSide,uniforms:{seconds:clock,bovine:{value:+cow}},
    vertexShader:`attribute vec2 joint;attribute vec4 root,pace,life;
    uniform float seconds,bovine;
    varying vec3 pt,fibre,N;varying float part,seed;
    void main(){
      part=joint.y;seed=life.y;
      float stride=pace.z+seed*39.;
      float activeRun=smoothstep(.01,1.,life.z);
      float nod=sin(3.2*seconds+seed*57.);
      vec3 p=position,n=normalize(normal);
      float a=0.;vec2 pivot=vec2(.645,.231);
      if(joint.x==1.)a=(-1.35+.12*bovine)*(1.-pace.w)+.05*nod+.051*activeRun*sin(stride*2.);
      if(joint.x>=2. && joint.x<=5.){
        float fore=step(3.5,joint.x);
        float phase=stride+3.14159*fract(.5*joint.x)*2.+fore*(2.+activeRun);
        float reach=clamp((.59-p.y)*1.85,0.,1.);
        p.z+=.166*activeRun*sin(phase)*reach;
        p.y+=.096*activeRun*max(0.,cos(phase))*reach;
        p.z+=.057*sin(reach*3.14)*activeRun*(fore*2.-1.);
      }
      if(joint.x==6.)p.x+=.12*nod*(.75-p.y);
      p.yz-=pivot;
      p.yz=vec2(p.y*cos(a)+p.z*sin(a),p.z*cos(a)-p.y*sin(a))+pivot;
      n.yz=vec2(n.y*cos(a)+n.z*sin(a),n.z*cos(a)-n.y*sin(a));
      if(joint.x==1. && part==6.)p.z+=.006*sin(stride+nod);
      p.y+=.026*activeRun*sin(2.*stride)*smoothstep(.14,.52,p.y);
      float sink=smoothstep(joint.x==1.?.62:.24,1.,life.x);
      p*=root.w*(1.-.62*sink);p.y-=sink*root.w*.39;
      vec2 d=normalize(pace.xy);
      pt=root.xyz+vec3(p.x*d.y+p.z*d.x,p.y,p.z*d.y-p.x*d.x);
      N=vec3(n.x*d.y+n.z*d.x,n.y,n.z*d.y-n.x*d.x);
      fibre=position;
      gl_Position=projectionMatrix*viewMatrix*vec4(pt,1.);
    }`,
    fragmentShader:`varying vec3 pt,fibre,N;varying float part,seed;
    ${noise}
    void main(){
      vec3 n=normalize(N);
      vec2 uv=fibre.zy+fibre.x*vec2(.57,.36);
      float crimp=noise(uv*vec2(119.,75.)+noise(uv*36.)*2.);
      float tuft=noise(uv*vec2(28.,19.)+.34*crimp);
      float grain=hash(floor(uv*263.));
      vec3 c=vec3(.976,.898,.749);
      if(part<.5)c*=.41+.57*crimp+.39*tuft+.19*grain;
      else if(part<1.5)c=vec3(.427,.189,.109)*(.71+.22*tuft+.23*grain+.21*seed);
      else if(part<2.5)c*=.83+.24*crimp;
      else if(part<3.5)c=vec3(.596,.321,.265);
      else if(part<4.5)c=vec3(.061,.034,.027);
      else if(part<5.5)c=vec3(.209,.088,.041);
      else if(part<6.5)c=vec3(1.,.576,.076);
      vec3 eye=normalize(cameraPosition-pt);
      float rim=1.-max(0.,dot(n,eye));
      float light=max(0.,dot(n,vec3(.24,.48,-.84)));
      c*=vec3(.62,.528,.463)+.24*n.y+vec3(.76,.61,.42)*light;
      c*=.63+.41*smoothstep(.07,.51,fibre.y);
      c+=vec3(1.,.729,.371)*rim*rim*(.055+.35*light);
      if(part==7.)c=vec3(1.);
      gl_FragColor=vec4(haze(c,length(pt-cameraPosition)*.58),1.);
    }`
  }),close?5:cow?32:65,['root','pace','life']);
}

function remnants(scene:T.Scene,clock:Timer){
  const pos:number[]=[],tri:number[]=[];
  for(let j=0;j<=6;j++)for(let i=0;i<9;i++){
    const a=i*6.283/9,r=Math.sin(j*.5236),k=pos.length/3,l=k+(i+1)%9-i;
    pos.push(r*Math.cos(a),Math.cos(j*.5236),r*Math.sin(a));
    if(j)tri.push(k-9,l-9,k,k,l-9,l);
  }
  const g=new T.InstancedBufferGeometry();
  g.setAttribute('position',new T.Float32BufferAttribute(pos,3));g.setIndex(tri);
  return instances(scene,g,new T.ShaderMaterial({side:T.DoubleSide,uniforms:{seconds:clock},
    vertexShader:`attribute vec4 spot,age;uniform float seconds;varying vec3 dye;
    void main(){
      float a=age.x,seed=age.y;
      vec3 p=position;
      if(spot.w>.5){
        p.xz*=.117*(1.-.63*p.y);p.y*=.14;
        p.y+=.13+max(0.,1.2-4.*a*a)+max(0.,.25-11.*abs(a-.72)*abs(a-.72));
        dye=vec3(.924,.543,.094)*(.66+.36*position.y+.39*position.x);
      }else{
        float fluff=.87+.15*sin(5.*position.y+seed*41.)+.09*cos(position.x*7.);
        p*=vec3(.034,.026,.033)*(.74+.65*seed)*fluff*(1.-smoothstep(.23,.62+.23*seed,a));
        p.z+=.006*sin(22.*position.x+seed*68.);p.y+=p.x*sin(a*6.+seed*48.);
        p.x+=a*a*1.48;
        p+=vec3(cos(seed*38.)*a,1.02+2.45*a-1.94*a*a+.34*seed,sin(seed*38.)*a);
        dye=vec3(.997,.917,.765)*(.83+.17*position.y+.11*seed);
      }
      gl_Position=projectionMatrix*viewMatrix*vec4(spot.xyz+p,1.);
    }`,fragmentShader:`varying vec3 dye;void main(){gl_FragColor=vec4(dye,1.);}`
  }),1800,['spot','age']);
}

export function livestock(scene:T.Scene,stock:T.InstancedMesh,clock:Timer){
  const p=stock.instanceMatrix.array,m=stock.geometry.getAttribute('motion').array,state=stock.geometry.getAttribute('life').array;
  const packs=[animal(scene,false,false,clock),animal(scene,true,false,clock),animal(scene,false,true,clock),animal(scene,true,true,clock)];
  const bits=remnants(scene,clock);
  return (view:View,obstructs:(x:number,y:number,z:number,r:number)=>boolean)=>{
    for(let i=0;i<stock.count;i++){
      const j=i*16+12,k=i*4,cow=i>=65,x=p[j],y=p[j+1],z=p[j+2],d=view(x,y+.7,z,2);
      if(d<0 || d>112 || obstructs(x,y+.7,z,cow?1.63:1.04))continue;
      const t=state[k],seed=state[k+1],duration=cow?1.06:.78;
      if(t<duration){
        const close=packs[2+Number(cow)],set=d<22 && close.count<close.capacity?close:packs[Number(cow)];
        const r=12*set.count++,a=set.data;
        a[r]=x;a[r+1]=y;a[r+2]=z;a[r+3]=(cow?1.65:.87)*(.95+.1*seed);
        for(let l=0;l<4;l++){a[r+4+l]=m[k+l];a[r+8+l]=state[k+l];}
        a[r+8]=t/duration;
      }else if(cow || t-duration<.85){
        for(let l=0;l<(cow?1:27);l++){
          const r=8*bits.count++,a=bits.data;
          a[r]=x;a[r+1]=y;a[r+2]=z;a[r+3]=Number(cow);
          a[r+4]=t-duration;a[r+5]=(seed+l*.618)%1;
        }
      }
    }
    for(const set of packs)set.submit();
    bits.submit();
  };
}
