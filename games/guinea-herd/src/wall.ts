import * as THREE from 'three';
import {noise} from './canyon.ts';

const smooth=THREE.MathUtils.smoothstep;

// Seven chipped corners on the exposed face, five on the back. Two
// offset crowns break the flat face and catch light when the stone tips.
export function masonry(scene:THREE.Scene,shadow:boolean,capacity:number){
  const g=new THREE.InstancedBufferGeometry();
  const points:number[]=[],cuts:number[]=[],indices:number[]=[];
  if(shadow){
    points.push(-1,0,-1,1,0,-1,1,0,1,-1,0,1);
    indices.push(0,1,2,0,2,3);
  }else{
    for(const [x,y,u,v] of [[-1,-1,1,0],[1,-1,0,0],[1,1,0,1],[1,1,1,0],[-1,1,1,0],[-1,1,0,1],[-1,-1,0,1],
      [-1,-1,0,0],[1,-1,0,0],[1,1,0,0],[-1,1,1,0],[-1,1,0,1]]){
      const j=points.length/3;
      points.push(x,y,j<7?1:-1);cuts.push(u,v,j+1);
    }
    points.push(0,0,1,0,0,-1);cuts.push(0,0,13,0,0,14);
    const back=[7,8,9,9,10,11,7];
    for(let i=0;i<7;i++){
      const j=(i+1)%7,a=back[i],b=back[j];
      indices.push(12,i,j,i,a,j);
      if(a!==b)indices.push(j,a,b,13,b,a);
    }
    g.setAttribute('chisel',new THREE.Float32BufferAttribute(cuts,3));
  }
  g.setAttribute('position',new THREE.Float32BufferAttribute(points,3));
  g.setIndex(indices);
  const data=new Float32Array(capacity*12);const packed=new THREE.InstancedInterleavedBuffer(data,12);
  packed.setUsage(THREE.DynamicDrawUsage);
  g.setAttribute('centre',new THREE.InterleavedBufferAttribute(packed,4,0));
  g.setAttribute('spin',new THREE.InterleavedBufferAttribute(packed,4,4));
  g.setAttribute('block',new THREE.InterleavedBufferAttribute(packed,4,8));
  const common=`
    attribute vec4 centre,spin,block;
    vec3 rotateStone(vec3 v){
      vec4 q=spin/max(.00001,length(spin));
      return v+2.*cross(q.xyz,cross(q.xyz,v)+q.w*v);
    }`;
  const material=new THREE.ShaderMaterial(shadow?{
    side:THREE.DoubleSide,transparent:true,depthWrite:false,
    vertexShader:`${common}
      varying vec2 shade;
      varying float opacity;
      void main(){
        vec3 a=rotateStone(vec3(block.x,0.,0.));
        vec3 b=rotateStone(vec3(0.,block.y,0.));
        vec3 c=rotateStone(vec3(0.,0.,block.z));
        vec2 extent=abs(a.xz)+abs(b.xz)+abs(c.xz);
        float high=abs(a.y)+abs(b.y)+abs(c.y);
        shade=position.xz;
        float reach=high*1.8;
        vec2 p=centre.xz+shade*(extent+vec2(.075,reach))+
          vec2(-.24,1.)*(centre.y*1.96+reach*shade.y);
        opacity=.73-.39*smoothstep(.08,.86,centre.y-high);
        gl_Position=projectionMatrix*viewMatrix*vec4(p.x,.004,p.y,1.);
      }`,
    fragmentShader:`
      varying vec2 shade;
      varying float opacity;
      void main(){
        float fade=1.-smoothstep(.51,1.,max(abs(shade.x),abs(shade.y)));
        gl_FragColor=vec4(.071,.039,.052,fade*opacity);
      }`
  }:{
    side:THREE.DoubleSide,
    vertexShader:`${common}
      attribute vec3 chisel;
      varying vec3 pt,local,span,centreWorld;
      varying float grainId;
      void main(){
        span=block.xyz;
        float small=2.*min(span.x,min(span.y,span.z));
        vec3 chip=fract(vec3(.367,.754,.195)*(chisel.z+block.w*7.17+centre.w*13.9));
        vec2 cut=chisel.xy*small*(.244+.206*chip.xy);
        vec2 shoulder=mix(vec2(-.025),vec2(.176*small),chip.xy*chip.xy);
        vec2 inset=mix(shoulder,cut,chisel.xy);
        if(position.z<0.)inset=mix(vec2(-.014,-.007),cut*.46,chisel.xy);
        local.xy=position.xy*(span.xy-inset);
        local.z=position.z*(span.z-small*(.026+.217*chip.z));
        if(chisel.z>12.){
          local.xy=(chip.xy-.5)*span.xy*.74;
          local.z=position.z*(span.z+.015+.023*chip.z);
        }
        // Thin wedges stay with their parent when the wall breaks.
        if(block.w<0.){
          float side=2.*step(.5,fract(centre.w*7.9))-1.;
          local*=vec3(.36,.24,.39);
          local.x+=side*(span.x*.66);
          local.y-=span.y*.77;
          local.z+=span.z*.42;
        }
        local.x*=2.*step(.5,centre.w)-1.;
        local.y*=2.*step(.5,fract(centre.w*3.7))-1.;
        centreWorld=centre.xyz;
        pt=centre.xyz+rotateStone(local);
        grainId=centre.w;
        gl_Position=projectionMatrix*viewMatrix*vec4(pt,1.);
      }`,
    fragmentShader:`
      varying vec3 pt,local,span,centreWorld;
      varying float grainId;
      ${noise}
      void main(){
        vec3 facet=normalize(cross(dFdx(pt),dFdy(pt)));
        vec3 q=local/span;
        vec3 n=normalize(.64*facet+.62*normalize(pt-centreWorld));
        vec2 p=vec2(local.x-.71*local.z,local.y+.13*local.x+.63*local.z)*5.6+grainId*27.;
        p+=.145*noise(p*1.8);
        float wash=noise(p*vec2(1.03,.79));
        float grain=hash(floor(p*131.));
        float pits=noise(p*4.74+2.3*wash+.32*grain);
        float grit=noise(p*26.+pits*2.);
        float crack=1.-smoothstep(.008,.041,abs(wash+.116*pits+.03*grit-.517));
        vec3 c=mix(vec3(.424,.405,.407),vec3(.758,.649,.535),.58*grainId+.42*wash);
        float stain=smoothstep(.49,.79,.62*wash+.38*pits+.16*grit);
        c=mix(c,vec3(.318,.322,.34),stain*.68);
        float lichen=smoothstep(.84,1.,pits+.15*grain+.25*grit-.23*wash);
        c=mix(c,mix(vec3(.56,.588,.416),vec3(.88,.48,.204),step(.89,grainId)),lichen*.72);
        vec3 r=max(q,-q);
        float edge=max(min(r.x,r.y),min(r.z,max(r.x,r.y)));
        float border=smoothstep(.55,1.02,edge+.109*(pits-.5));
        float light=.785+.315*n.y+.126*n.x+.081*facet.y;
        c*=light*(.641+.183*grain+.248*grit+.322*pits-.15*crack*grit)*(.79+.35*fract(grainId*7.));
        c*=1.-.58*border;
        c*=.91+.09*smoothstep(.1,.7,wash+.23*grit);
        c*=.64+.36*smoothstep(-1.,-.16,q.y);
        c+=vec3(.48,.297,.124)*smoothstep(.24,.99,n.y)*(.42+.58*grit);
        c+=vec3(.33,.212,.106)*border*smoothstep(.34,.97,q.y)*(.34+grain);
        c*=.57+.43*smoothstep(.0,.25,pt.y);
        gl_FragColor=vec4(c,1.);
      }`
  });
  const mesh=new THREE.Mesh(g,material);
  mesh.frustumCulled=false;scene.add(mesh);
  return {data,submit(n:number){g.instanceCount=n;packed.needsUpdate=true;}};
}

export function wall(scene:THREE.Scene,stones:THREE.InstancedMesh){
  const block=stones.geometry.getAttribute('block').array,spin=stones.geometry.getAttribute('spin').array;
  const cue=stones.geometry.getAttribute('cue').array,pos=stones.instanceMatrix.array;
  const rock=masonry(scene,false,block.length/2),shade=masonry(scene,true,block.length/4);
  // The half-metre rows immediately in front of the dry stack. Lay the
  // grass under fallen stones, without editing simulation-owned columns.
  const crushed=new Float32Array(56*40);
  const ages={arrival:-1,breach:-1,passage:-1,crushed};
  let packed=false,asleep=false;
  return {ages,update(camera:THREE.PerspectiveCamera,t:number){
    ages.arrival=cue[1]?Math.max(0,t-cue[1]/64):-1;
    ages.breach=cue[5]?Math.max(0,t-cue[5]/64):-1;
    ages.passage=cue[9]?Math.max(0,t-cue[9]/64):-1;
    const quiet=cue[4*stones.count-1]===1;
    if(!packed || (ages.arrival>=0 && !(quiet && asleep))){
      let count=stones.count;
      packed=true;
      const rumble=ages.arrival<0 || ages.breach>=0?0:.002+.004*cue[3];
      crushed.fill(0);
      for(let i=0;i<stones.count;i++){
        const j=12*i,k=4*i,p=16*i+12,r=rock.data;
        r[j]=pos[p];r[j+1]=pos[p+1];r[j+2]=pos[p+2];r[j+3]=(i*.618034)%1;
        if(block[k+1]<.124 && pos[p+1]>1.05 && Math.abs(pos[p+2])<.2){
          r[j+1]+=rumble*Math.sin(87*t+i*17);
          r[j+2]+=rumble*Math.cos(61*t+i*5);
        }
        if(r[j+2]>0 && r[j+1]<.77){
          const row=Math.floor(r[j+2]*2),col=Math.floor((r[j]+14)*2);
          for(let z=Math.max(0,row-1);z<=Math.min(39,row+1);z++){
            for(let x=col-1;x<=col+1;x++){
              const dx=r[j]-(x*.5-13.75),dz=r[j+2]-(z*.5+.25);
              const load=(1-smooth(dx*dx+dz*dz,.15,.46))*(1-smooth(r[j+1],.29,.77));
              crushed[z*56+x]=Math.max(crushed[z*56+x],load);
            }
          }
        }
        for(let u=0;u<4;u++){r[j+4+u]=spin[k+u];r[j+8+u]=block[k+u];}
      }
      // Chinking sits in the recess behind the front lip. No separate
      // shadow pass is needed for slivers tucked under the main stones.
      const data=rock.data;
      for(let i=0;i<stones.count;i++){
        const j=i*12;
        if(data[j+8]<.145 || data[j+9]<.12 || i%3===2)continue;
        const start=12*count++;
        for(let k=0;k<11;k++)data[start+k]=data[j+k];
        data[start+11]=-1-data[j+11];
      }
      for(let j=0;j<stones.count*12;j++)shade.data[j]=data[j];
      rock.submit(count);shade.submit(stones.count);
    }

    asleep=quiet;
    const close=smooth(t,.32,3.14);
    const back=ages.arrival<0?0:smooth(ages.arrival,2.102,2.64);
    const flee=Math.max(0,ages.passage-.31);
    const pan=smooth(flee,0,1.22),run=smooth(flee,.81,1.98);
    const x=-.81*(1-close)+.034*close+.32*back+3.77*pan-1.39*run;
    const y=.92-.398*close+.224*back+1.24*pan-1.595*run;
    const z=4.84-4.026*close+3.94*back+(1.55*flee+.212*flee*flee)*smooth(flee,0,.56);
    camera.position.set(x,y,z);
    camera.lookAt(.016*close+.46*pan+1.36*run,.84-.336*close+.39*back+.08*pan-.78*run,
      1.63*flee*(1-run)+(z-2.86)*run);
    camera.fov=47-5*close+14*back+6*pan;
    camera.updateProjectionMatrix();camera.updateMatrixWorld();
  }};
}
