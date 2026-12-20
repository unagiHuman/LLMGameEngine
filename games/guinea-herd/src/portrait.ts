import * as THREE from 'three';
import {batch,length} from './batch.ts';

export function portrait(scene: THREE.Scene,view: NonNullable<typeof globalThis.portraitView>) {
  scene.background=new THREE.Color(0xf0ede5);
  const camera=new THREE.OrthographicCamera(-1,1,1,-1,.01,8);
  const pitch=view==='top'?Math.PI/2:view==='quarter' ? .24:0;
  const c=Math.cos(pitch),s=Math.sin(pitch);
  camera.up.set(0,c,-s);
  camera.position.set(0,3*s,3*c);
  camera.lookAt(0,0,0);
  const cycle=view==='walk'||view==='run', legs=view==='legs';
  const cols=cycle?4:legs?2:3, count=cols*2;
  const cellWidth=cycle?1.40:legs?1.09:view==='front' ? .81:1.22;
  const cellHeight=legs?.52:view==='quarter' ? .88:view==='top' ? .76:.69;
  function resize(){
    const aspect=innerWidth/innerHeight;
    camera.top=length*.5*Math.max(2*cellHeight,cols*cellWidth/aspect);
    camera.bottom=-camera.top;
    camera.right=camera.top*aspect;
    camera.left=-camera.right;
    camera.updateProjectionMatrix();
  }
  resize();
  const group=batch(scene,new THREE.Vector3(0,0,1),3,count,true);
  const coats=[2,1,0,3,1,0], seeds=[.109,.238,.408,.56,.718,.914];
  const sizes=[1,.94,1.04,.96,1.08,.90];
  for (let i=0;i<count;i++){
    const x=(i%cols-(cols-1)/2)*cellWidth;
    const y=(.5-Math.floor(i/cols))*cellHeight;
    const individual=cycle||legs?0:i, scale=sizes[individual];
    const dx=legs?[0,-1,-.73,-.56][i]:view==='front'?0:view==='quarter'?-.76:-1;
    const dz=Math.sqrt(1-dx*dx);
    const phase=cycle?i/8:0;
    const floor=y*c-(legs?.112:.255)*scale;
    group.data.set([(x-(cycle?.065:0))*length,floor*length,-y*s*length,scale,
      dx,dz,phase,view==='run'?15:view==='walk'?1.25:0,coats[individual],seeds[individual],0,1],i*12);
    if(cycle){
      const line=new THREE.Mesh(new THREE.PlaneGeometry(length*1.333,length*.0036),
        new THREE.MeshBasicMaterial({color:0x897a68,side:THREE.DoubleSide}));
      line.position.set(x*length,floor*length,-length*.46);
      scene.add(line);
    }
  }
  function update(){
    group.count=count;
    group.submit();
  }
  return {camera,resize,update};
}
