import * as THREE from 'three';
import {bend,noise} from './canyon.ts';

const cols=56,exit=60,stride=4*cols;
const smooth=THREE.MathUtils.smoothstep;

// Adjacent cell centres share vertices. The ground interpolates the actual remaining fraction.
function floor(scene:THREE.Scene,rows:number){
  const points:number[]=[],indices:number[]=[],values:number[]=[];
  for(let i=0;i<rows*cols;i++){
    const z=exit-.25-Math.floor(i/cols)*.5;
    points.push(bend(z)+(i%cols)*.5-13.75,0,z);
    values.push(1,0,0);
    if(i>=cols && i%cols) indices.push(i-cols-1,i-cols,i-1,i-1,i-cols,i);
  }
  const live=new THREE.Float32BufferAttribute(values,3);
  const geo=new THREE.BufferGeometry();
  geo.setAttribute('position',new THREE.Float32BufferAttribute(points,3));
  geo.setAttribute('growth',live);
  geo.setIndex(indices);
  const ground=new THREE.Mesh(geo,new THREE.ShaderMaterial({
    side:THREE.DoubleSide,
    vertexShader:`
      attribute vec3 growth;
      varying vec3 cover; varying vec2 land;
      void main(){
        cover=growth;
        land=position.xz;
        gl_Position=projectionMatrix*viewMatrix*vec4(position,1.);
      }`,
    fragmentShader:`
      varying vec3 cover; varying vec2 land;
      ${noise}
      void main(){
        float d=length(vec3(land.x,0.,land.y)-cameraPosition);
        float mottled=noise(land*1.18);
        float fleck=noise(land*15.);
        float root=smoothstep(.21,.94,cover.x*(1.-.86*cover.y)+.67*(fleck-.5)+.41*(mottled-.5));
        vec3 clay=mix(vec3(.192,.093,.067),vec3(.529,.302,.174),.51*mottled+.49*fleck);
        vec3 c=mix(clay,vec3(.147,.113,.039)*(.66+mottled),root);
        if(d<6.){
          float grit=noise(land*97.+mottled);
          c*=.52+.53*grit+.31*fleck+.13*hash(floor(land*497.));
          vec2 gravel=land*19.;
          float seed=hash(floor(gravel));
          vec2 q=fract(gravel)-.5+.46*(fract(seed*vec2(71.,51.))-.5);
          q.y+=q.x*(seed-.5);
          float radius=.022+.233*seed*seed*seed;
          float stone=1.-smoothstep(radius*.67,radius,length(q*vec2(1.,1.37)));
          vec3 pebble=mix(vec3(.19,.12,.096),vec3(.51,.411,.323),fract(seed*29.));
          pebble*=clamp(.81-q.y*3.4,.43,1.39);
          c=mix(c,pebble,stone*(1.-smoothstep(3.,6.,d))*(1.-.77*root));
        }
        // Recent foot traffic darkens the packed lanes, leaving the gaps sunlit.
        c*=1.28-1.21*smoothstep(.13,.62,cover.z);
        // Preserve the red wake and its uncut margins around the bend.
        float wake=smoothstep(27.,51.,d)*(1.-cover.x);
        c=mix(c,vec3(.55,.222,.107)*(.81+.33*mottled),wake*(1.-smoothstep(.01,.32,cover.z)));
        gl_FragColor=vec4(haze(c,d*(1.-.34*root-.31*wake)),1.);
      }`
  }));
  ground.frustumCulled=false;
  scene.add(ground);
  return live;
}

function instances(scene:THREE.Scene,geo:THREE.InstancedBufferGeometry,material:THREE.ShaderMaterial,capacity:number){
  const data=new Float32Array(capacity*4);
  const buffer=new THREE.InstancedBufferAttribute(data,4).setUsage(THREE.DynamicDrawUsage);
  geo.setAttribute('tuft',buffer);
  const mesh=new THREE.Mesh(geo,material);
  mesh.frustumCulled=false;
  scene.add(mesh);
  let warm=true;
  return {data,count:0,submit(){
    if(warm && !this.count){data[1]=800;this.count=1;}
    warm=false;
    mesh.visible=this.count>0;
    geo.instanceCount=this.count;
    if(this.count){
      buffer.clearUpdateRanges();
      buffer.addUpdateRange(0,this.count*4);
      buffer.needsUpdate=true;
    }
    this.count=0;
  }};
}

// Three nested populations. Each fades out by thinning in place, preserving the other roots.
function reeds(scene:THREE.Scene,clock:{value:number},level:number){
  const pos:number[]=[],uv:number[]=[],leaf:number[]=[],idx:number[]=[];
  let state=107+level;
  const rand=()=>((state=Math.imul(state,1664525)+1013904223>>>0)/4294967296);
  const blades=[42,16,6][level],segments=[4,2,2][level];
  for(let i=0;i<blades;i++){
    const angle=i*2.39996, x=rand(),z=rand();
    const head=level===0 && i===0;
    const droop=head?.079:.066+.232*rand(),height=head?.892:.711+.182*rand();
    const width=head?.00094:[.00285,.0045,.0098][level]*(.62+.75*rand());
    function point(t:number,side:number,radius:number){
      pos.push(x,height,z); uv.push(t,side);
      leaf.push(angle,droop,width,radius);
    }
    for(let k=0;k<=segments;k++){
      const a=pos.length/3;
      for(const side of [-1,1]) point(k/segments,side,0);
      if(k<segments) idx.push(a,a+1,a+2,a+2,a+1,a+3);
    }
    if(head) for(let k=0;k<7;k++){
      const a=pos.length/3,t=.806+.019*k,s=k%2?1:-1;
      point(t,0,.0006);point(t+.023,s,.0027);point(t+.062,s,.008);point(t+.028,s,.0012);
      idx.push(a,a+1,a+3,a+1,a+2,a+3);
    }
  }
  const geo=new THREE.InstancedBufferGeometry();
  geo.setAttribute('position',new THREE.Float32BufferAttribute(pos,3));
  geo.setAttribute('uv',new THREE.Float32BufferAttribute(uv,2));
  geo.setAttribute('blade',new THREE.Float32BufferAttribute(leaf,4));
  geo.setIndex(idx);
  return instances(scene,geo,new THREE.ShaderMaterial({
    side:THREE.DoubleSide,uniforms:{seconds:clock,lod:{value:level}},
    vertexShader:`
      attribute vec4 tuft,blade;
      uniform float seconds,lod;
      varying vec3 pigment;
      varying vec2 strip;
      void main(){
        vec2 site=tuft.xy;
        float seed=fract(dot(site,vec2(26.71,13.32))+site.x*site.y*1.127);
        vec2 crown=site+.326*(fract(seed*vec2(4.51,13.81))-.5);
        vec2 root=crown+(position.xz-.5)*.182;
        float d=length(vec3(root.x,0.,root.y)-cameraPosition);
        float farLimit=lod<.5?6.:lod<1.5?16.:49.+31.*smoothstep(1.7,3.8,cameraPosition.y);
        float fade=1.-smoothstep(.54*farLimit,farLimit,d);
        float id=fract(seed*3.84+blade.x*2.1);
        float heading=blade.x+6.283*seed;
        vec2 dir=vec2(cos(heading),sin(heading));
        float t=uv.x;
        float wave=sin(dot(root,vec2(1.44,.87))-seconds*2.13);
        float gust=sin(dot(root,vec2(-.69,1.72))+seconds*3.09);
        // The front runs through the patch from -Z. Each blade yields at a different load.
        // Negative values carry a gust ahead of contact, without shortening the grass.
        float ripple=max(0.,-tuft.w);
        float load=max(0.,tuft.w);
        float bendSide=smoothstep(-.06,.06,root.x-cameraPosition.x)*2.-1.;
        float lag=.39*(root.y-site.y)+.27*(id-.5);
        float impact=smoothstep(.02,.40,load);
        float fold=smoothstep(.055,.60,load-lag*impact);
        float shiver=4.*fold*(1.-fold)+ripple;
        float press=smoothstep(.19,.75,load-lag*impact);
        float cut=clamp(tuft.z+(id-.42)*.66*(1.-tuft.z)*tuft.z,0.,1.);
        cut*=1.-press*(.82+.135*id);
        float u=min(t,cut);
        float flutter=.024*gust;
        flutter+=mix(.37,.12,smoothstep(2.,17.,d))*sin(heading+seconds*29.+root.y*3.)*shiver;
        vec2 sweep=vec2(.037+.081*wave+.044*gust+flutter,.028*gust);
        sweep+=vec2(dir.x*.34+.27*bendSide,.39+.16*id)*fold;
        sweep+=ripple*vec2(.28*gust,.31+.14*wave);
        vec2 p=root+u*u*sweep+dir*blade.y*u*(.48+.74*u+.16*seed);
        float stature=position.y-.061*seed;
        float h=(stature*u-.14*blade.y*u*u*u)*(1.-.63*fold);
        float seedHead=step(.0001,blade.w);
        float taper=1.-u*u;
        float width=blade.z*taper*(.93+.39*wave*wave);
        width=mix(width,blade.w*smoothstep(.94,1.,cut),seedHead);
        // Medium and distant bundles must not turn into broad sheets when trampled.
        width*=1.-press*mix(.19,1.,step(.5,lod));
        width*=smoothstep(.001,.029,cut);
        width*=1.-press*(.39+.48*id)*smoothstep(0.,max(.001,cut),u);
        // The more distant blades stand in for a cluster, never a sheet at the lens.
        float narrow=smoothstep(.42,1.76,d);
        width*=mix(lod<.5?.69:.06,1.,narrow);
        p+=uv.y*fade*width*vec2(-dir.y,dir.x);
        h*=mix(1.,fade,step(1.5,lod));
        float nearLens=1.-smoothstep(.19,.50,length(cameraPosition.xz-p));
        h*=1.-nearLens*(1.-smoothstep(.88,1.04,cameraPosition.y));
        vec3 world=vec3(p.x,h,p.y);
        gl_Position=projectionMatrix*viewMatrix*vec4(world,1.);
        float sunward=max(0.,dot(normalize(world-cameraPosition),normalize(vec3(.075,.145,-1.))));
        float glow=sunward*sunward*sunward;
        glow*=glow;glow*=glow;
        float gold=.57*id+.43*seed;
        vec3 deep=mix(vec3(.061,.068,.019),vec3(.261,.303,.061),gold);
        vec3 tip=mix(vec3(.58,.302,.091),vec3(1.,.831,.392),gold);
        float lit=smoothstep(.20,.79,h+.17*id);
        vec3 c=mix(deep,tip,lit)*(.63+.37*abs(dir.y)+.17*wave);
        c+=vec3(.37,.254,.082)*glow*lit+vec3(.22,.168,.09)*seedHead;
        c=mix(c,vec3(.39,.245,.061)+vec3(.49,.43,.181)*id,.9*press);
        c+=vec3(.26,.204,.056)*shiver*u;
        pigment=mix(c,vec3(.914,.665,.362),min(.6,.012*d));
        strip=vec2(uv.y,u*fade);
      }`,
    fragmentShader:`
      varying vec3 pigment;
      varying vec2 strip;
      void main(){
        float rib=abs(strip.x);
        float rim=.27*rib*rib;
        vec3 c=pigment+vec3(1.,.811,.41)*rim*strip.y;
        gl_FragColor=vec4(c,1.);
      }`
  }),[660,3600,12400][level]);
}

// Broken tips rise only over the active cutting edge. Their arcs end below the canopy.
function chaff(scene:THREE.Scene,clock:{value:number}){
  const geo=new THREE.InstancedBufferGeometry();
  const points:number[]=[],index:number[]=[];
  for(let i=0;i<4;i++){
    const k=points.length/3;
    points.push(-1,-1,i,1,-.25,i,-.6,1,i);
    index.push(k,k+1,k+2);
  }
  geo.setAttribute('position',new THREE.Float32BufferAttribute(points,3));
  geo.setIndex(index);
  return instances(scene,geo,new THREE.ShaderMaterial({
    side:THREE.DoubleSide,uniforms:{seconds:clock},
    vertexShader:`
      attribute vec4 tuft;
      uniform float seconds;
      varying vec3 colour;
      void main(){
        float a=fract(dot(tuft.xy,vec2(.263,.785))+position.z*.618);
        float b=fract(a*73.17+tuft.y*.239);
        float t=fract(seconds*(1.54+b*.81)+a*27.83);
        float arc=4.*t*(1.-t);
        float turn=6.283*(b+t*(.57+a));
        vec2 axis=vec2(cos(turn),sin(turn));
        float lift=tuft.z*(.33+.66*b);
        vec3 root=vec3(tuft.x+(a-.5)*(.52+t),.29+.29*tuft.w+arc*lift,
          tuft.y+(b-.5)*.6+.48*t);
        vec4 v=viewMatrix*vec4(root,1.);
        float size=smoothstep(1.45,3.1,-v.z)*smoothstep(.02,.54,tuft.z)*smoothstep(.015,.27,arc);
        v.xy+=size*((.012+.022*a)*position.x*axis+(.0012+.0021*b)*position.y*vec2(-axis.y,axis.x));
        colour=mix(vec3(.31,.235,.045),vec3(1.,.872,.359),.25+.65*b+.1*axis.x);
        gl_Position=projectionMatrix*v;
      }`,
    fragmentShader:`
      varying vec3 colour;
      void main(){gl_FragColor=vec4(colour,1.);}`
  }),960);
}

function dust(scene:THREE.Scene,clock:{value:number}){
  const geo=new THREE.InstancedBufferGeometry();
  geo.setAttribute('position',new THREE.Float32BufferAttribute([-1,-1,0,1,-1,0,1,1,0,-1,1,0],3));
  geo.setIndex([0,1,2,0,2,3]);
  return instances(scene,geo,new THREE.ShaderMaterial({
    transparent:true,depthWrite:false,uniforms:{seconds:clock},
    vertexShader:`
      attribute vec4 tuft;
      uniform float seconds;
      varying vec2 q,sampleAt;
      varying float strength,clearance;
      void main(){
        q=position.xy;
        bool low=tuft.w<0.;
        float phase=tuft.x*4.03+tuft.y*.96;
        float ripple=sin(seconds*1.77+phase);
        // Broad eddies persist across rows. The crest breaks up before the banks.
        float billow=.5+.5*sin(.87*tuft.x+.15*tuft.y-.92*seconds);
        float h=.44+.26*ripple+.93*billow*billow+(.28+.43*billow)*tuft.w;
        float settle=smoothstep(5.52,6.64,seconds);
        h*=1.-.67*settle;
        if(low) h=.66+.17*ripple;
        bool stamp=tuft.w< -1.5;
        if(stamp)h=.26+(-tuft.w-2.)*2.09+.16*ripple;
        vec3 p=vec3(tuft.x+(low?.12:.46)*ripple,h,tuft.y);
        vec4 v=viewMatrix*vec4(p,1.);
        vec2 size=low?vec2(.64,.144):vec2(1.68+.52*cos(phase)-.24*settle,.53+h*.61);
        if(stamp)size=vec2(1.34,.47+h*.3);
        v.xy+=q*size;
        // Soften the intersection of the moving dust with the valley floor.
        clearance=(h+q.y*size.y*viewMatrix[1].y)*(low?15.:3.);
        strength=tuft.z*(low?smoothstep(.49,2.2,-v.z):smoothstep(1.9,6.,-v.z));
        sampleAt=q*vec2(2.65,2.14)+fract(phase*.134)*37.-vec2(seconds*.59,seconds*.23);
        gl_Position=projectionMatrix*v;
      }`,
    fragmentShader:`
      varying vec2 q,sampleAt;
      varying float strength,clearance;
      ${noise}
      void main(){
        vec2 curl=sampleAt+.31*vec2(sin(sampleAt.y*2.42+.44*sampleAt.x),cos(sampleAt.x*1.8-.53*sampleAt.y));
        float n=noise(vec2(.84*curl.x-.54*curl.y,.54*curl.x+.84*curl.y)*1.41);
        float f=.18+.72*n;
        vec2 taper=1.-q*q;
        float alpha=taper.x*taper.y*strength*smoothstep(.16,.83,f)*smoothstep(0.,1.,clearance);
        gl_FragColor=vec4(mix(vec3(.945,.523,.175),vec3(1.,.902,.545),f),alpha);
      }`
  }),620);
}

export function sward(scene:THREE.Scene,field:Float32Array,clock:{value:number}){
  const rows=Math.min(380,Math.floor(field.length/(4*cols)));

  const layers=[0,1,2].map(level=>reeds(scene,clock,level));
  const mist=dust(scene,clock);
  const tips=chaff(scene,clock);
  const ground=floor(scene,rows);
  return (camera:THREE.PerspectiveCamera,front:number,wall?:{arrival:number,breach:number,crushed:Float32Array})=>{
    const eye=camera.position,m=camera.matrixWorldInverse.elements;
    const sy=Math.tan(camera.fov*Math.PI/360),sx=sy*camera.aspect;
    const breach=wall?1:smooth(clock.value,6,6.32);
    const hidden=smooth(clock.value,2.05,2.65)*(1-smooth(clock.value,4.54,5.96));
    const grassRange=wall?21:50+31*smooth(eye.y,1.7,3.8);
    const extent=17+Math.min(12,eye.y*2.8)+hidden*6;
    // Same 50-tick beat as ValleyFlow. The footprint remains fixed in
    // world space while the crest of dust rolls away from it.
    const step=Math.floor((clock.value*64-400)/50),stamp=(400+step*50)/64;
    const age=clock.value-stamp;
    const impact=!wall && step>=0 && step<5 ? smooth(age,0,.068)*(1-smooth(age,.15,.59)) : 0;
    const heel=-26.8+3.58*stamp+.105*Math.sin(4.19*stamp)+2.97;
    const side=step%2===0?-1:1;
    let screen=false;
    for(let r=0;r<rows;r++){
      const z=exit-.25-r*.5,dz=z-eye.z,c=bend(z);
      let intact=true;
      for(let j=0;j<cols;j++){
        const cell=r*cols+j,k=cell*4,press=field[k+1];
        const left=wall && z>0 && z<20 ? field[k]*(1-wall.crushed[(2*exit-1-r)*cols+j]) : field[k];
        ground.array[cell*3]=left;
        const traffic=field[k+2];
        const ahead=r+1<rows?field[k+stride+1]:0;
        const touch=Math.min(1,6*press+6*traffic+breach);
        ground.array[cell*3+2]=traffic;
        ground.array[cell*3+1]=Math.min(1,.65*press+1.29*traffic+.51*ahead*touch);
        if(left<.999 || press>.001) intact=false;
        // Outside the short wall shot only the ground cover changes.
        if(wall && Math.abs(dz)>grassRange)continue;
        const x=c+j*.5-13.75,dx=x-eye.x;
        const depth=-m[2]*dx-m[6]*(.4-eye.y)-m[10]*dz;
        if(depth<-.9 || Math.abs(m[0]*dx+m[8]*dz)>sx*depth+1.3 ||
           Math.abs(m[1]*dx+m[5]*(.4-eye.y)+m[9]*dz)>sy*depth+1.3) continue;
        const d2=dx*dx+dz*dz+eye.y*eye.y;
        if(left>(wall ? .04 : .003) && d2<grassRange*grassRange){
          // A yielding tuft leans into its neighbour before the bite reaches it.
          const push=r+2<rows?field[k+2*stride+1]:0;
          const load=Math.min(1,.37*press+.63*traffic+.57*(1-left)+touch*(.30*ahead+.16*push));
          // Approach is local to each half-metre lane. The leading gust ruffles
          // the standing tops, leaving the full-height sight barrier in place.
          let response=load;
          if(load<.05 && r+6<rows){
            const wave=.35*push+.41*field[k+3*stride+1]+.24*field[k+6*stride+1];
            response-=1.18*wave*(1-smooth(load,0,.05));
          }
          if(impact && load<.08 && z>heel-1 && z<heel+4){
            const distance=Math.abs(x-4.3*side)*.26+Math.abs(z-heel-5*age);
            response-=impact*(1-smooth(distance,.7,2.2))*(1-smooth(load,0,.08));
          }
          const burst=smooth(load,.035,.35)*(1-smooth(load,.42,.94))*smooth(left,.43,.87);
          if(burst>.02 && d2<400 && tips.count<960){
            const o=tips.count++*4;
            tips.data[o]=x;tips.data[o+1]=z;
            tips.data[o+2]=burst*(1-smooth(Math.sqrt(d2),15,20));
            tips.data[o+3]=left;
          }
          // At full pressure only the close blades have any width left.
          const limit=load>.96?1:3;
          for(let l=d2<49?0:d2<289?1:2;l<limit;l++){
            const set=layers[l],o=set.count++*4;
            set.data[o]=x;set.data[o+1]=z;set.data[o+2]=left;set.data[o+3]=response;
          }
        }
        if(wall)continue;
        if(impact && traffic>.09 && Math.abs(x-side*4.3)<3.6 && Math.abs(z-heel+age*4)<2.7 &&
           j%3===0 && r%3===0 && dz<-.95 && mist.count<620){
          const o=mist.count++*4;
          const along=1-smooth(Math.abs(z-heel+age*4),.5,2.65);
          mist.data[o]=x+age*side;mist.data[o+1]=z;
          mist.data[o+2]=.62*impact*along*(1-smooth(Math.abs(x-side*4.3),1.8,3.6));
          mist.data[o+3]=-2-age;
        }
        // The front can already be beside the lens. Follow the pressure
        // wave over that shoulder so the strike is still visible behind it.
        if(impact && traffic>.53 && Math.abs(x-side*3.48)<2.7 && j%3===0 && r%3===0 &&
           dz< -2 && mist.count<620){
          const wave=Math.abs(z-heel+5.65+age*8.4);
          if(wave<2.5){
            const o=mist.count++*4;
            mist.data[o]=x+.45*age*side;mist.data[o+1]=z;
            mist.data[o+2]=.86*impact*(1-smooth(wave,.43,2.5))*(1-smooth(Math.abs(x-side*3.48),1,2.7));
            mist.data[o+3]=-2.42-age;
          }
        }
        if(traffic>.85 && d2<52 && dz<-.88 && eye.y<3 && r%3===0 && (j+r)%4===0 && mist.count<620){
          const o=mist.count++*4;
          mist.data[o]=x;mist.data[o+1]=z;
          mist.data[o+2]=.32*traffic*(1-smooth(d2,25,52))*(1-smooth(eye.y,1,3));
          mist.data[o+3]=-1;
        }
        if(r+1<rows && r%6===0 && (j+r/3)%6===0 && dz< -2.45 && dz> -extent && mist.count<620){
          const activity=field[k+2]+field[k+6]+field[k+stride+2]+field[k+stride+6];
          const fade=(1-smooth(-dz,extent*.67,extent))*smooth(-dz,2.45,4.3);
          const margin=smooth(11.86-Math.abs(x-c),0,2.6);
          if(activity>.025 && margin>0){
            const o=mist.count++*4;
            const seed=(cell*137%311)/311;
            mist.data[o]=x+.98*(seed-.5);mist.data[o+1]=z+.91*(cell*57%113/113-.5);
            mist.data[o+2]=Math.min(.89,activity*fade*margin*(.075+.31*left+.26*hidden))*(1-.76*smooth(eye.y,1,4));
            mist.data[o+3]=left;
          }
        }
      }
      if(intact && z>front+.4 && dz<-.90) screen=true;
    }
    ground.needsUpdate=true;
    for(const set of layers) set.submit();
    tips.submit();
    if(wall && wall.arrival>=0){
      const burst=wall.breach>=0;
      const elapsed=burst?wall.breach:wall.arrival;
      for(let i=0;i<(burst?53:16);i++){
        const seed=i*.75487%1,x=(i*.618034%1-.5)*9;
        const a=burst?elapsed-seed*.52:(elapsed+seed*.68)%.68;
        if(a<0 || a>1.5)continue;
        const o=mist.count++*4;
        mist.data[o]=x+.27*a*(seed-.5);
        mist.data[o+1]=burst ? .32+a*(1.1+seed*3.7):.24;
        mist.data[o+2]=burst ? .19*smooth(a,0,.15)*(1-smooth(a,.48,1.5)):
          .048*smooth(elapsed,0,.4)*Math.sin(a*4.62);
        mist.data[o+3]=-2-(burst?a*(.53+.42*seed):a*.63);
      }
    }
    mist.submit();
    return screen;
  };
}
