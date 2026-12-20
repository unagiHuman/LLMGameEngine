import {rocks,halfWidth,bankEdge,waterAt} from './current.ts';
import * as T from 'three';
import {noise} from './canyon.ts';
export type View=(x:number,y:number,z:number,r:number)=>number;
export const outcrops=(globalThis.outcrops||'').split('|').map(s=>s.split(',').map(Number));
export const groundY=(x:number,z:number)=>{
  const d=-z;
  if(d>338 && d<384)return d<361?-9:-21;
  if(d>=384)return -21+Math.max(0,4-.002*(x*x+(d-464)**2));
  if(d>=330)return -11.144+(d-330)*.268;
  if(d>=278)return -(d-278)*.21430769;
  if(d>=158)return Math.min(1,(d-158)*.08,Math.abs(d-237)*.05)*1.65;
  if(d>=130)return 0;
  return Math.min(1,(130-d)*.09)*(.68*Math.sin(.069*x+.05*z)+.5*Math.cos(.091*z-.034*x)+.21*Math.sin(.151*x-.112*z));
};
type Clock={value:number};

export function instances(scene:T.Scene,g:T.InstancedBufferGeometry,m:T.ShaderMaterial,n:number,names:string[]){
  const mesh=new T.Mesh(g,m);scene.add(mesh);mesh.frustumCulled=false;
  let warm=true;
  const data=new Float32Array(4*n*names.length),b=new T.InstancedInterleavedBuffer(data,4*names.length);
  b.setUsage(T.DynamicDrawUsage);
  names.forEach((name,i)=>g.setAttribute(name,new T.InterleavedBufferAttribute(b,4,i*4)));
  return {data,count:0,capacity:n,submit(){
    if(warm && this.count===0){data[1]=-500;data[3]=data[5]=1;this.count=1;}
    warm=false;
    g.instanceCount=this.count;mesh.visible=this.count>0;
    if(this.count){b.clearUpdateRanges();b.addUpdateRange(0,this.count*4*names.length);b.needsUpdate=true;}
    this.count=0;
  }};
}

function borders(scene:T.Scene){
  const pos:number[]=[],tri:number[]=[],colors:number[]=[];
  let seed=187;
  const rand=()=>((seed=Math.imul(seed,1664525)+1013904223>>>0)/4294967296);
  function solid(x:number,y:number,z:number,w:number,h:number,d:number,kind:number,n=6,lean=0,reach=0){
    const start=pos.length/3,a=rand()*6.28;
    for(let j=0;j<3;j++)for(let i=0;i<n;i++){
      const t=a+i*6.283/n,r=kind===2?1:(j===1?1.03:j===2?.72:.9)*(.85+rand()*.26);
      pos.push(x+lean*.5*j+Math.cos(t)*w*r,y+h*(.5*j+(kind===2?0:(rand()-.5)*.15)),z+reach*.5*j+Math.sin(t)*d*r);
      colors.push(kind);
      const k=start+n*j+i,l=start+n*j+(i+1)%n;
      if(j)tri.push(k,l,k-n,k-n,l,l-n);
      if(j===2 && i>0 && i<n-1)tri.push(k,start+2*n,l);
    }
  }
  for(let side of [-1,1])for(let axis=0;axis<2;axis++){
    const limit=axis?60:130;
    for(let j=0;j<2;j++)for(let v=axis?-60:-470;v<=limit;v+=1.44){
      const x=axis?v+j*.5:60*side,z=axis?(side>0?130:-470):v+j*.5;
      if(z< -130 && z> -158 || z< -338 && z> -384)continue;
      solid(x,groundY(x,z)-.18+j*.52,z,axis?.93:.42,.69+rand()*.16,axis?.42:.93,0,5);
    }
  }
  for(const [x,z,r,kind] of outcrops){
    const y=groundY(x,z);
    if(kind===0){
      solid(x,y-.27,z,r,r*1.29,r,0,9);
      for(let i=0;i<7;i++)solid(x+.76*r*Math.cos(i),y-.32,z+.76*r*Math.sin(i),r*.39,r*(.37+rand()*.54),r*.38,0);
    }else if(kind===1){
      const goal=z===-464,scale=goal?1.76:1;
      solid(x,y-.24,z,.31*scale,scale*3.6,.33*scale,2,9,.24,-.18);
      for(let i=0;i<(goal?9:5);i++){
        const u=i*2.4,arm=i===0?.18:1.45+.47*rand();
        const a=Math.cos(u)*arm*scale,b=Math.sin(u)*arm*scale;
        const h=scale*(i===0?5.3:3.5+1.14*rand());
        solid(x+.11,y+1.63*scale,z-.09,.136*scale,h-1.68*scale,.136*scale,2,6,a,b);
        solid(x+a,y+h-.79*scale,z+b,1.12*scale,1.6*scale,1.03*scale,1,7);
        for(let j=0;j<20;j++){
          const radius=(.38+.47*rand())*scale,q=scale*(.36+1.08*rand());
          solid(x+a+q*Math.cos(j*2.4),y+h+scale*(rand()*1.32-.86),z+b+q*Math.sin(j*2.4),radius,radius*1.49,radius*.92,1,6);
        }
      }
    }else{
      for(let j=-5;j<=5;j+=2)solid(x+j,groundY(x+j,z)-.19,z,.15,1.46,.14,2);
      for(let j=-4;j<=4;j+=2)for(let k of [.54,1])solid(x+j,groundY(x+j,z)+k,z,1.64,.13,.1,2,12);
    }
  }
  // Broken shelves and basalt boulders down the wet margins.
  for(let i=0;i<184;i++){
    const x=rand()*119-59.5,z=(i%2?-130:-158)+(rand()-.5)*2;
    const r=.17+rand()*.83;
    solid(x,-1.36,z,r,r*1.75,r*.74,3);
  }
  for(const [x,z,r] of rocks){
    const h=waterAt(x,z,2);
    solid(x,h-1.28,z,r,1.18+.81*r,r*.74,3,8);
    solid(x+.64*r,h-1.21,z+.48*r,.46*r,1.21+.24*r,.44*r,3);
  }
  for(let i=0;i<136;i++){
    const x=-25+14*rand(),z=-143+(i%2?-1:1)*halfWidth(x);
    const r=.086+.44*rand();
    solid(x,-1.58,z,r,1.48+.35*rand(),r*.88,3,5);
  }
  for(let i=0;i<370;i++){
    const x=rand()*119-59.5,side=i%2?-1:1,z=side<0?-338:-384;
    const radius=.46+rand()**2*2.9,depth=rand()**2*42;
    solid(x,groundY(x,z)-depth-radius*2,z+side*(depth*.054+.46),radius,radius*(1.9+.33*rand()),radius*1.17,0,6);
  }
  const g=new T.BufferGeometry();
  g.setAttribute('position',new T.Float32BufferAttribute(pos,3));g.setAttribute('kind',new T.Float32BufferAttribute(colors,1));g.setIndex(tri);
  const m=new T.Mesh(g,new T.ShaderMaterial({side:T.DoubleSide,
    vertexShader:`attribute float kind; varying float what;varying vec3 pt;
    void main(){pt=position;what=kind;gl_Position=projectionMatrix*viewMatrix*vec4(pt,1.);}`,
    fragmentShader:`varying float what;varying vec3 pt;${noise}
    void main(){
      vec3 n=normalize(cross(dFdx(pt),dFdy(pt)));
      vec2 uv=pt.xy+vec2(.68,.32)*pt.z;
      float g=noise(uv*4.)*.54+.31*noise(uv*32.)+.15*hash(floor(uv*201.));
      if(what>.5 && what<1.5){
        if(g<.345 || length(pt-cameraPosition)<2.8)discard;
        g=.3*g+.45*noise(uv*19.)+.25*hash(floor(uv*125.));
      }
      vec3 col=what<.5?mix(vec3(.24,.218,.234),vec3(.73,.62,.46),g):
        what<1.5?mix(vec3(.104,.134,.045),vec3(.667,.688,.222),smoothstep(.18,.84,g)):vec3(.32,.244,.164)*(.61+g);
      if(what>2.5)col=vec3(.33,.31,.284)*(.69+.47*g)*(.39+.61*smoothstep(-1.19,-.54,pt.y));
      float s=max(0.,dot(n,vec3(.17,.4,-.9)));
      col*=vec3(.66,.56,.51)+vec3(1.,.73,.47)*s+n.y*.17;
      gl_FragColor=vec4(haze(col,length(pt-cameraPosition)*.72),1.);
    }`}));
  m.frustumCulled=false;scene.add(m);
}

function tussocks(scene:T.Scene,clock:Clock,blades:number,limit:number){
  const g=new T.InstancedBufferGeometry(),pos:number[]=[],tri:number[]=[];
  let state=7811;
  const rand=()=>((state=Math.imul(state,1664525)+1013904223>>>0)/4294967296);
  for(let i=0;i<blades;i++){
    const j=pos.length/3,x=rand()-.5,z=rand()-.5,h=.29+rand()*.49;
    const angle=rand()*6.28,w=blades>80?.014:.041;
    const dx=w*Math.cos(angle),dz=w*Math.sin(angle);
    pos.push(x-dx,-.036,z-dz,x+dx,-.036,z+dz,x+dz*9,h,z+dx*5);
    tri.push(j,j+1,j+2);
  }
  g.setIndex(tri);g.setAttribute('position',new T.Float32BufferAttribute(pos,3));
  return instances(scene,g,new T.ShaderMaterial({side:T.DoubleSide,uniforms:{seconds:clock},
    vertexShader:`attribute vec4 tuft;attribute vec4 shade;uniform float seconds;varying vec3 dye;
    void main(){
      float h=max(0.,position.y);
      float seed=fract(17.17*tuft.x+41.23*tuft.z);
      vec3 p=position;
      p.xz*=vec2(1.-2.*step(.5,seed),1.-2.*step(.5,fract(seed*13.)));
      p.x+=h*h*.38*sin(tuft.x*.78+tuft.z*1.3-seconds*2.7);
      p.y*=tuft.w*(.64+.39*seed);
      ${Number(globalThis.followPig??-1)>=0?`
      vec2 ray=-vec2(viewMatrix[0].z,viewMatrix[2].z);
      vec2 offset=p.xz+tuft.xz-cameraPosition.xz;
      float along=clamp(dot(offset,ray)/max(.01,dot(ray,ray)),0.,.86);
      p.y*=smoothstep(.20,.36,length(offset-ray*along));
      `:`
      vec2 ray=-vec2(viewMatrix[0].z,viewMatrix[2].z);
      vec2 offset=p.xz+tuft.xz-cameraPosition.xz;
      float along=clamp(dot(offset,ray)/max(.01,dot(ray,ray)),0.,3.4);
      p.y*=mix(.13,1.,smoothstep(.27,.81,length(offset-ray*along)));
      `}p.x+=h*(1.-smoothstep(.09,.43,tuft.w))*.72;
      p+=tuft.xyz;
      float d=length(p-cameraPosition);
      vec3 base=mix(vec3(.104,.126,.033),vec3(.218,.192,.053),seed);
      vec3 tip=mix(vec3(.65,.68,.21),vec3(1.,.781,.334),fract(position.x*12.+seed));
      dye=mix(base,tip,smoothstep(.025,.76,h)*(.67+.47*seed));
      dye=mix(dye*shade.x,vec3(.899,.672,.373),1.-exp(-.014*d));
      gl_Position=projectionMatrix*viewMatrix*vec4(p,1.);
    }`,fragmentShader:`varying vec3 dye;void main(){gl_FragColor=vec4(dye,1.);}`}),limit,['tuft','shade']);
}

export function meadow(scene:T.Scene,field:Float32Array,clock:Clock){
  borders(scene);
  const g=new T.BufferGeometry(),points:number[]=[],tri:number[]=[],values:number[]=[];
  for(let i=0;i<121*601;i++){
    const x=i%121-60,z=Math.floor(i/121)-470;
    points.push(x,groundY(x,z),z+bankEdge(x,z));values.push(1);
    if(z< -130 && z>=-158 || z< -338 && z>=-384 || Math.abs(z+237)<1.5)values[i]=0;
    if(z> -158 && z<=-130 || z> -384 && z<=-338)continue;
    if(i>=121 && i%121)tri.push(i-122,i-1,i,i-122,i,i-121);
  }
  // Displace the visual fringe, retaining the exact grazed cells for scoring.
  const verge=new Int32Array(values.length);
  for(let i=0;i<verge.length;i++){
    const x=i%121,z=Math.floor(i/121);
    const dx=Math.round(1.65*Math.sin(.26*z+.17*x)+1.14*Math.sin(.73*z+.41*x)+.46*Math.sin(x*7.7+z*11.8));
    const dz=Math.round(1.83*Math.cos(.31*x-.23*z)+1.19*Math.sin(.83*x-.29*z)+.52*Math.cos(z*4.2-x*1.7));
    verge[i]=4*(Math.min(119,Math.max(1,x+dx))+120*Math.min(599,Math.max(1,z+dz)));
  }
  const cover=new T.Float32BufferAttribute(values,1),shade=new T.Float32BufferAttribute(values,1);
  g.setAttribute('shade',shade);
  const staticLight=new Float32Array(values.length).fill(1);
  function shadow(light:Float32Array,x:number,z:number,rx:number,rz:number){
    for(let i=Math.max(0,Math.floor(470+z-rz));i<=Math.min(600,470+z+rz);i++)
      for(let j=Math.max(0,Math.floor(60+x-rx));j<=Math.min(120,60+x+rx);j++){
        const s=((i-470-z)/rz)**2+((j-60-x)/rx)**2;
        light[i*121+j]=Math.min(light[i*121+j],.34+.66*s*s);
      }
  }
  for(const [x,z,r,type] of outcrops){
    if(type===2)shadow(staticLight,x,z+.56,6.4,1.67);
    else shadow(staticLight,x-.24,z+1.6,r+1.55,r+3.8);
  }
  g.setAttribute('position',new T.Float32BufferAttribute(points,3));g.setAttribute('cover',cover);g.setIndex(tri);
  const ground=new T.Mesh(g,new T.ShaderMaterial({side:T.DoubleSide,
    vertexShader:`attribute float cover,shade;varying vec3 pt;varying float growth,light;
    void main(){light=shade;growth=cover;pt=position;gl_Position=projectionMatrix*viewMatrix*vec4(pt,1.);}`,
    fragmentShader:`varying vec3 pt;varying float growth,light;${noise}
    void main(){
      float dist=length(pt-cameraPosition);
      float a=noise(pt.xz*.62),b=noise(pt.xz*7.3),f=hash(floor(pt.xz*87.));
      float ragged=noise(vec2(.42*pt.x+.24*a,.52*pt.z-.5*b));
      float root=smoothstep(.19,.78,growth+.27*(b-.5)+.37*(a-.5)+.58*(ragged-.5));
      vec3 grass=mix(vec3(.18,.22,.053),vec3(.728,.603,.211),.57*a+.24*b+.19*f);
      vec3 earth=mix(vec3(.218,.118,.076),vec3(.614,.339,.164),a*.38+b*.48+f*.14);
      vec3 c=mix(earth,grass,root)*(.78+.39*f);
      float bank=min(abs(pt.z+130.),abs(pt.z+158.));
      c=mix(c,vec3(.16,.132,.095)*(.54+f),1.-smoothstep(.08,1.28,bank+.35*b));
      float air=dist*.53/(1.+.00035*cameraPosition.y*cameraPosition.y);
      gl_FragColor=vec4(haze(c*light,air),1.);
    }`}));
  ground.frustumCulled=false;scene.add(ground);
  const near=tussocks(scene,clock,204,300),far=tussocks(scene,clock,39,1250);
  return (camera:T.PerspectiveCamera,view:View,stock:T.InstancedMesh,leadX:number,leadZ:number,radius:number,height:number,grazing:number)=>{
    shade.array.set(staticLight);
    if(radius>0 && Math.abs(groundY(leadX,leadZ)-height)<4)shadow(shade.array,leadX-.34,leadZ+radius*.48,radius*1.43,radius*2);
    const roots=stock.instanceMatrix.array,life=stock.geometry.getAttribute('life').array;
    for(let i=0;i<stock.count;i++)if(life[4*i]<.67){
      const k=i*16+12,r=i<65?1.03:1.65;
      shadow(shade.array,roots[k],roots[k+2]+.5*r,r,r*1.55);
    }
    shade.needsUpdate=true;
    // Preserve bent fringe on cropped boundaries, using the same cover for the soil.
    for(let i=0;i<cover.array.length;i++){
      const x=Math.min(119,i%121),z=Math.min(599,Math.floor(i/121)),j=(x+120*z)*4;
      const k=verge[i];
      const base=field[j]+field[x?j-4:j]+field[z?j-480:j]+field[x&&z?j-484:j];
      cover.array[i]=values[i]*(.045*base+.205*(field[k]+field[k-4]+field[k-480]+field[k-484]));
    }
    cover.needsUpdate=true;
    const eye=camera.position;
    for(let j=0;j<field.length;j+=4){
      const x=field[j+2],y=field[j+1],z=field[j+3];
      if(z< -130 && z> -158 || z< -338 && z> -384 || Math.abs(z+237)<1.3)continue;
      const d=(x-eye.x)**2+(z-eye.z)**2;
      if(d>1600 || view(x,y+.3,z,.91)<0)continue;
      const cell=(j>>2)+Math.floor(j/480);
      const fringe=cover.array[cell];
      let stems=.25*field[j]+.75*fringe;
      if(grazing>0 && !field[j])stems+=grazing*(.54+.41*Math.sin(1.68*x+z)*Math.cos(z*.97));
      if(!stems){
        if(!fringe && !field[j-4] && !field[j+4] && !field[j-480] && !field[j+480])continue;
        stems=(.09+.54*fringe)*(.75+.25*Math.sin(j*1.37));
      }else stems*=.68+.32*fringe;
      const set=d<256?near:far;
      if(set.count>=set.capacity)continue;
      const k=set.count++*8;
      set.data[k+4]=shade.array[(j>>2)+Math.floor(j/480)];
      set.data[k]=x;set.data[k+1]=y;set.data[k+2]=z;set.data[k+3]=(z< -158 && z> -338?1.38:1)*stems*Math.min(1,(1600-d)*.0025);
    }
    near.submit();far.submit();
  };
}
