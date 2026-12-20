import {samples,flotsam,waterAt,rocks,halfWidth,bankEdge} from './current.ts';
import * as T from 'three';
import {noise} from './canyon.ts';
import {instances,groundY} from './range.ts';
import {masonry} from './wall.ts';

type Clock={value:number};
function field(scene:T.Scene,points:number[],indices:number[],material:T.ShaderMaterial){
  const g=new T.BufferGeometry();
  g.setAttribute('position',new T.Float32BufferAttribute(points,3));g.setIndex(indices);
  const mesh=new T.Mesh(g,material);mesh.frustumCulled=false;scene.add(mesh);
  return mesh;
}
function cliffs(scene:T.Scene){
  const xyz:number[]=[],tri:number[]=[];
  function rim(x:number,z:number,dx:number,dz:number,n:number,depth:number,sign:number){
    const base=xyz.length/3;
    for(let i=0;i<=n;i++){
      const a=x+i*dx,b=z+i*dz,y=groundY(a,b);
      for(let j=0;j<=10;j++){
        const q=j/10,edge=(Math.sin(a*.76+b*3)+Math.sin(a*2.7+b*4.23))*.47;
        const w=sign*q*(depth>4?3.4:1)*(.7+edge+.52*Math.sin(i*4.9+j*5.01));
        xyz.push(a-w*dz,y-depth*q,b+w*dx+bankEdge(a,b));
        const k=base+11*i+j;if(i*j)tri.push(k,k-1,k-11,k-11,k-1,k-12);
      }
    }
  }
  for(const z of [-130,-158,-338,-384])rim(-60,z,1,0,120,z< -200?79:2.5,z===-130||z===-338?-1:1);
  // Low irregular gravel bank, round nose and long tapered wake.
  for(let j=0;j<=56;j++){
    const x=-25+j*.25,h=halfWidth(x),o=xyz.length/3;
    for(let i=0;i<5;i++){
      const edge=i===0 || i===4;
      xyz.push(x,edge?-2:.059*Math.sin(j*2.7+i*5)-.024,-143+(i-2)*(edge?.53:.99)*h);
      if(i*j){const k=o+i;tri.push(k,k-1,k-5,k-5,k-1,k-6);}
    }
  }
  field(scene,xyz,tri,new T.ShaderMaterial({side:T.DoubleSide,vertexShader:`
    varying vec3 pt; void main(){pt=position;gl_Position=projectionMatrix*viewMatrix*vec4(pt,1.);}`,
    fragmentShader:`varying vec3 pt;${noise}
    void main(){
      vec3 n=normalize(cross(dFdx(pt),dFdy(pt)));
      vec2 uv=pt.xy+pt.z*vec2(.84,.39);
      float cleft=noise(uv*vec2(.79,.12)+.21*noise(uv));
      float grain=noise(uv*6.)+.23*hash(floor(uv*128.));
      float bed=fract(.57*pt.y+.13*pt.x+.31*noise(uv*.49));
      vec3 c=mix(vec3(.121,.09,.112),vec3(.657,.43,.277),cleft*.71+.25*grain);
      c*=.53+.31*grain+.27*n.y+.26*n.x+.27*smoothstep(.01,.084,bed);
      float fog=smoothstep(16.,83.,-pt.y);
      if(pt.z> -199.)c*=.42+.46*smoothstep(-1.16,0.,pt.y);
      gl_FragColor=vec4(mix(haze(c,length(pt-cameraPosition)*.35),vec3(.831,.616,.455),fog*.91),1.);
    }`}));
}

export function crossing(scene:T.Scene,clock:Clock,stones:T.InstancedMesh){
  cliffs(scene);
  const xyz:number[]=[],idx:number[]=[],flow:number[]=[];
  for(let j=0;j<=56;j++)for(let i=0;i<=240;i++){
    const k=j*241+i,o=k*5;xyz.push(i*.5-60,samples[o+2],-158+j*.5+(j===0?-.74:j===56?.74:0));
    flow.push(samples[o],samples[o+1],samples[o+3],samples[o+4]);
    if(i*j)idx.push(k,k-1,k-241,k-241,k-1,k-242);
  }
  for(const [y,z,d] of [[-2.5,-144,14],[-79,-361,27]]){
    const k=xyz.length/3;xyz.push(-75,y,z-d,75,y,z-d,-75,y,z+d,75,y,z+d);
    idx.push(k,k+1,k+2,k+2,k+1,k+3);
    for(let j=0;j<4;j++)flow.push(1,0,1,0);
  }
  const wake={value:new T.Vector3()},tail={value:new T.Vector3()},debris=flotsam();
  const water=field(scene,xyz,idx,new T.ShaderMaterial({uniforms:{seconds:clock,wake,tail},side:T.DoubleSide,
    vertexShader:`attribute vec4 current;varying vec4 fieldData;varying vec3 pt;uniform float seconds;uniform vec3 wake,tail;
    void main(){
      pt=position;fieldData=current;
      vec2 axis=tail.xz-wake.xz;
      vec2 q=pt.xz-wake.xz;float k=clamp(dot(q,axis)/max(.001,dot(axis,axis)),0.,1.);
      vec2 offset=q-k*axis;
      float contact=1.-smoothstep(.35,2.15,length(offset));
      if(pt.y> -2.4){
        float f=1.-smoothstep(.25,2.3,length(offset-vec2(1.7,0.)));
        fieldData.xy=fieldData.xy*(1.-.75*contact-1.15*f)+vec2(0.,2.*contact*sign(offset.y+.1)-f);
        fieldData.w+=.88*contact+.39*f;
        pt.y+=contact*.24+.024*sin(pt.x*3.+pt.z*2.-3.*seconds);
      }
      gl_Position=projectionMatrix*viewMatrix*vec4(pt,1.);
    }`,
    fragmentShader:`varying vec3 pt;varying vec4 fieldData;uniform float seconds;${noise}
    vec3 advect(vec2 p,vec2 flow,float t){
      vec2 a=p-flow*t;
      float swirl=noise(a*.91);
      vec2 curl=vec2(swirl,noise(a*.61+2.))-.5;
      float thread=noise((p-flow*t*.94+curl*.72)*vec2(1.4,6.8));
      float fine=noise((p-flow*t*1.12+curl*.25)*vec2(5.4,18.));
      return vec3(swirl,thread,fine);
    }
    void main(){
      vec2 p=pt.xz;
      if(pt.y< -30.){
        float river=1.-smoothstep(2.,3.4,abs(p.y+361.+sin(p.x*.22)*4.+noise(p)));
        gl_FragColor=vec4(mix(vec3(.665,.465,.36),vec3(.709,.746,.681),river*.73)+.1*noise(p*3.),1.);return;
      }
      float cycle=fract(seconds*.69);
      vec3 a=advect(p,fieldData.xy,(cycle-.5)*1.45);
      vec3 b=advect(p,fieldData.xy,(fract(cycle+.5)-.5)*1.45);
      vec3 f=mix(a,b,abs(2.*cycle-1.));
      float web=1.-abs(2.*f.y-1.);
      float foam=smoothstep(.355,.65,fieldData.w*(.33+.72*web)+.53*(f.x-.5)+.62*(f.z-.5));
      float lee=smoothstep(-20.,-10.,p.x)*(1.-smoothstep(-3.,13.,p.x))*(1.-smoothstep(4.,11.,abs(p.y+143.)));
      float channels=smoothstep(.22,.69,.58*f.x+.31*f.z+.29*web);
      foam*=1.-lee*(1.-channels*mix(.92,web*web,smoothstep(-11.,5.,p.x)));
      vec3 n=normalize(cross(dFdx(pt),dFdy(pt)));n*=sign(n.y);
      vec3 eye=normalize(cameraPosition-pt);
      float sun=pow(max(0.,dot(eye,normalize(vec3(.12+.45*(f.z-.5),.28-1.53*n.z+.34*(f.y-.5),1.)))),65.);
      float bottom=noise(p*4.)+.31*noise(p*19.);
      vec3 shallow=mix(vec3(.092,.235,.179),vec3(.42,.56,.351),bottom);
      vec3 c=mix(shallow,vec3(.013,.154,.188),fieldData.z);
      c+=vec3(.057,.26,.256)*(.24*f.x+.23*f.y+.13*f.z+max(0.,.37*n.x-.45*n.z));
      c+=vec3(1.,.65,.35)*sun*(.08+1.36*abs(n.z));
      c=mix(c,vec3(.89,.968,.929)*(.86+.2*f.z),foam);
      gl_FragColor=vec4(haze(c,length(pt-cameraPosition)*.19),1.);
    }`}));
  water.geometry.setAttribute('current',new T.Float32BufferAttribute(flow,4));
  const rubble=masonry(scene,false,1095),shadow=masonry(scene,true,1095);
  const spin=stones.geometry.getAttribute('spin').array,block=stones.geometry.getAttribute('block').array;
  const specks=new T.InstancedBufferGeometry();
  specks.setAttribute('position',new T.Float32BufferAttribute([-.5,0,0,.5,0,0,.14,1,.28,0,.36,-.41],3));
  specks.setIndex([0,1,2,0,2,3,1,2,3]);
  const spray=instances(scene,specks,new T.ShaderMaterial({side:T.DoubleSide,
    vertexShader:`attribute vec4 origin,tint;varying vec3 dye;
    void main(){dye=tint.xyz;gl_Position=projectionMatrix*viewMatrix*vec4(origin.xyz+origin.w*position*vec3(1.,1.74,.62)+vec3(.88*origin.w*position.y,0.,0.),1.);}`,
    fragmentShader:`varying vec3 dye;void main(){gl_FragColor=vec4(dye,1.);}`}),1300,['origin','tint']);
  function dot(x:number,y:number,z:number,s:number,r:number,g:number,b:number){
    const data=spray.data,k=spray.count++*8;
    data[k]=x;data[k+1]=y;data[k+2]=z;data[k+3]=s;data[k+4]=r;data[k+5]=g;data[k+6]=b;
  }
  return (x:number,y:number,z:number,skill:Float32Array,river:Float32Array,base:Float32Array,launch:Float32Array,obstructs:(x:number,y:number,z:number,r:number)=>boolean,reach:number,ready:number)=>{
    let count=0;
    if(Math.abs(z+237)<105)for(let i=0;i<stones.count;i++){
      const j=16*i+12,p=stones.instanceMatrix.array;
      if(obstructs(p[j],p[j+1],p[j+2],.72))continue;
      const k=12*count++,data=rubble.data;
      data[k]=p[j];data[k+1]=p[j+1];data[k+2]=p[j+2];data[k+3]=(i*.618)%1;
      for(let q=0;q<4;q++){data[k+4+q]=spin[4*i+q];data[k+8+q]=block[4*i+q];}
    }
    shadow.data.set(rubble.data);rubble.submit(count);shadow.submit(count);
    const bridge=skill[0]===1,u=Math.sin(base[2]),v=-Math.cos(base[2]);
    wake.value.set(bridge?base[0]:x,y,bridge?base[1]:z);
    tail.value.set(bridge?base[0]+river[0]*u:x,y,bridge?base[1]+river[0]*v:z);
    if(ready){
      const green=ready>0;
      for(let i=0;i<148;i++){
        const px=x+(i-74)*.19,pz=-337.84+.086*Math.sin(i*.43);
        if(Math.abs(px)<59.8)dot(px,groundY(px,pz)+.13,pz,.18,green?.54:1,green?1:.53,.31);
      }
    }
    if(bridge || !skill[0] && z< -118 && z> -158){
      const tx=bridge?base[0]+river[1]*u:x+reach*launch[2],tz=bridge?base[1]+river[1]*v:z+reach*launch[3];
      const island=Math.abs(tz+143)<halfWidth(tx),wet=tz< -130 && tz> -158 && !island;
      for(let i=0;i<110;i++){
        const a=i*.0571;
        const surface=wet?waterAt(tx,tz,2):groundY(tx,tz);
        dot(tx+1.31*Math.cos(a),surface+(wet?.34:.56)+.06*Math.cos(3*a+clock.value*4),tz+1.31*Math.sin(a),.132,wet?1:.6,wet?.6:1,.39);
      }
    }
    if(z< -82 && z> -214){
      debris.move(clock.value);
      for(let i=0;i<debris.x.length;i++){
        const px=debris.x[i],pz=debris.z[i],py=waterAt(px,pz,2)+.055;
        if(i%4===1)dot(px,py,pz,.173,.98,.588,.094);
        else for(let j=0;j<3;j++)dot(px+.093*j,py+.023*Math.sin(j*5+i),pz+.034*j,.073,.94,.978,.917);
      }
      for(let i=0;i<604;i++){
        const t=(i*.773)%1,s=(clock.value*1.6+.513*i)%1;
        const [rx,rz,r]=rocks[i%rocks.length];
        const along=i<432;
        const px=(along?rx-.92*r:wake.value.x+t*(tail.value.x-wake.value.x)-1.28)+s*.87;
        const pz=(along?rz:wake.value.z+t*(tail.value.z-wake.value.z))+Math.sin(i*7)*(along?r:.69);
        if(pz> -158 && pz< -130)dot(px,waterAt(px,pz,2)+1.43*s*(1-s),pz,.107*(1-s),.96,.96,.9);
      }
    }
    if(launch[1]>0 && !bridge && river[0]===0){
      const a=.8-launch[1];
      for(let i=0;i<420;i++){
        const t=i*2.4,r=skill[3]+a*(3+(i%9)*1.2);
        dot(x+r*Math.cos(t),y+(4+(i%5))*a-9*a*a,z+r*Math.sin(t),.13,.59,.34+.034*(i%9),.13);
      }
    }
    spray.submit();
  };
}
