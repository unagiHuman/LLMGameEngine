import * as THREE from 'three';
import {noise} from './canyon.ts';

const smooth=THREE.MathUtils.smoothstep;

// Two heptagons. The cut distances are in metres, independent of block size.
// Each of the twelve chisel patterns stays inside the collision planes.
function masonry(scene:THREE.Scene,shadow:boolean,capacity:number){
  const g=new THREE.InstancedBufferGeometry();
  const points:number[]=[],cuts:number[]=[],indices:number[]=[];
  if(shadow){
    points.push(-1,0,-1,1,0,-1,1,0,1,-1,0,1);
    indices.push(0,1,2,0,2,3);
  }else{
    for(const side of [-1,1]){
      let j=0;
      for(const [x,z,u,v] of [[-1,-1,1,0],[1,-1,0,0],[1,1,0,1],[1,1,1,0],[-1,1,1,0],[-1,1,0,1],[-1,-1,0,1]]){
        points.push(x,side,z);cuts.push(u,v,++j+side*7);
      }
    }
    for(let i=0;i<7;i++){
      const j=(i+1)%7;
      indices.push(i,j,j+7,i,j+7,i+7);
      if(i>0 && i<6)indices.push(0,i,j,7,j+7,i+7);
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
      varying vec3 pt,local,span;
      varying float grainId;
      void main(){
        vec3 chip=fract(vec3(.367,.754,.195)*(chisel.z+block.w*7.17));
        vec3 cut=vec3(chisel.x,.0,chisel.y)*(.011+.004*chip.x)+chip*.004;
        cut.y+=.012*chip.y*chip.y;
        local=position*(block.xyz-cut);
        span=block.xyz;
        pt=centre.xyz+rotateStone(local);
        grainId=centre.w;
        gl_Position=projectionMatrix*viewMatrix*vec4(pt,1.);
      }`,
    fragmentShader:`
      varying vec3 pt,local,span;
      varying float grainId;
      ${noise}
      void main(){
        vec3 n=normalize(cross(dFdx(pt),dFdy(pt)));
        vec2 p=vec2(local.x-.71*local.z,local.y+.07*local.x+.63*local.z)*4.6+grainId*27.;
        float wash=noise(p*vec2(1.03,.79));
        float grain=hash(floor(p*87.));
        float pits=noise(p*5.3+2.3*wash+.32*grain);
        float rust=smoothstep(.47,.94,wash+.23*(pits-.5)-.21*n.y);
        vec3 c=mix(vec3(.327,.307,.347),vec3(.57,.288,.17),rust);
        float lichen=smoothstep(.76,1.09,pits+.28*grain+.12*n.y-.26*wash);
        c=mix(c,vec3(.53,.591,.422),lichen*.94);
        vec3 gap=span-max(local,-local);
        float edge=min(max(gap.x,gap.y),max(gap.z,min(gap.x,gap.y)));
        float bevel=1.-smoothstep(.006,.029,edge+.008*(pits-.5));
        float sun=max(0.,dot(n,vec3(.074,.145,-.986)));
        float light=.74+.28*n.y+.12*n.x+sun;
        c*=light*(.65+.29*grain+.32*pits)*(.82+.35*grainId);
        c+=vec3(.37,.188,.058)*(sun+.59*max(n.y,0.));
        c*=.64+.36*smoothstep(.006,.061,edge);
        c+=vec3(.18,.121,.06)*bevel*smoothstep(.28,.94,local.y/span.y);
        c*=.61+.39*smoothstep(.0,.25,pt.y);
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
  const rock=masonry(scene,false,block.length/4),shade=masonry(scene,true,block.length/4);
  // The half-metre rows immediately in front of the dry stack. Lay the
  // grass under fallen stones, without editing simulation-owned columns.
  const crushed=new Float32Array(56*40);
  const ages={arrival:-1,breach:-1,passage:-1,crushed};
  return {ages,update(camera:THREE.PerspectiveCamera,t:number){
    ages.arrival=cue[1]?Math.max(0,t-cue[1]/64):-1;
    ages.breach=cue[5]?Math.max(0,t-cue[5]/64):-1;
    ages.passage=cue[9]?Math.max(0,t-cue[9]/64):-1;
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
    shade.data.set(rock.data);
    rock.submit(stones.count);shade.submit(stones.count);

    const close=smooth(t,0,3.2),rise=smooth(ages.arrival,1.18,3.52);
    const flee=Math.max(0,ages.passage),pan=smooth(flee,0,3.5);
    const x=-.68+.71*close+9.64*pan;
    const y=1.05-.37*close+1.86*rise+2.71*pan;
    const z=4.38-2.54*close+5.89*rise+1.48*Math.min(flee,6)*smooth(flee,0,.95);
    camera.position.set(x,y,z);
    camera.lookAt(x*(1-.87*pan),1.05-.26*close+.26*rise,Math.min(3.6,flee*1.1));
    camera.fov=49+9*rise-13*pan;
    camera.updateProjectionMatrix();camera.updateMatrixWorld();
  }};
}
