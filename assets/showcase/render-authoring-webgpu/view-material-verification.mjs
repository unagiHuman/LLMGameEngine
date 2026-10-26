const clone=x=>structuredClone(x);
const hash=async s=>[...new Uint8Array(await crypto.subtle.digest('SHA-256',new TextEncoder().encode(s)))].map(x=>x.toString(16).padStart(2,'0')).join('');
const packet=async scene=>{const body=JSON.stringify(scene);return{schemaVersion:3,sceneCanonicalJson:body,sceneSha256:await hash(body),scene};};
const decode=c=>c<=.04045?c/12.92:((c+.055)/1.055)**2.4;
function sample(t,u,v){const b=Uint8Array.from(atob(t.mips[0]),c=>c.charCodeAt(0)),w=t.width,h=t.height;
  const read=(x,y)=>{x=t.address==='Repeat'?(x%w+w)%w:Math.max(0,Math.min(w-1,x));y=t.address==='Repeat'?(y%h+h)%h:Math.max(0,Math.min(h-1,y));return Array.from(b.slice((y*w+x)*4,(y*w+x)*4+3),n=>t.colorSpace==='Srgb'?decode(n/255):n/255);};
  if(t.filter==='Nearest')return read(Math.floor(u*w),Math.floor(v*h));const x=u*w-.5,y=v*h-.5,i=Math.floor(x),j=Math.floor(y),a=x-i,c=y-j;
  return [0,1,2].map(k=>(1-c)*((1-a)*read(i,j)[k]+a*read(i+1,j)[k])+c*((1-a)*read(i,j+1)[k]+a*read(i+1,j+1)[k]));
}
// Independent double CPU matrix oracle; the executor uses its separate f32 ABI implementation.
function inverse(m){const a=Array.from({length:4},(_,r)=>[...m.slice(r*4,r*4+4),...Array.from({length:4},(_,c)=>Number(r===c))]);for(let c=0;c<4;c++){let p=c;for(let r=c+1;r<4;r++)if(Math.abs(a[r][c])>Math.abs(a[p][c]))p=r;[a[c],a[p]]=[a[p],a[c]];const d=a[c][c];for(let j=0;j<8;j++)a[c][j]/=d;for(let r=0;r<4;r++)if(r!==c){const k=a[r][c];for(let j=0;j<8;j++)a[r][j]-=k*a[c][j];}}return a.flatMap(r=>r.slice(4));}
const transform=(v,m)=>[0,1,2,3].map(c=>v.reduce((s,x,r)=>s+x*m[r*4+c],0));
export async function verifyViewMaterial(renderer,envelope,frame,manifest,url,report,check,reject,close){
  const w=renderer.width,h=renderer.height,scene=envelope.scene;
  check('common-material-packet3-and-field-prepass',envelope.schemaVersion===3&&manifest.plan.schemaVersion===3&&manifest.geometryPrepassIds.join(',')==='material-field-update');
  const field=()=>renderer.readBuffer('user-buffer-material-field');let values=await field();check('material-field-generated-before-raster',values.every((v,i)=>Math.abs(v-[.04,.08,.12,1][i%4])<1e-6));
  const image=await renderer.readBuffer('extracted'),fog=await renderer.readBuffer('user-color-view-depth'),depth=await renderer.readSceneDepth();
  const binding=scene.materials.find(m=>m.id==='linear').program,texture=name=>binding.textures.find(t=>t.name===name).texture;
  report.materialPixels=[];
  for(const [wx,wy] of [[.55-.7/6,-.12-.8/6],[.55+.7/6,-.12+.8/6]]){
    const x=Math.floor((wx+1)*w/2),y=Math.floor((wy+1)*h/2),index=y*w+x,u=((x+.5)/w*2-1-.55)/.7+.5,v=((y+.5)/h*2-1+.12)/.8+.5;
    const albedo=sample(texture('albedo'),u,v),gain=sample(texture('gainMap'),u,v)[0],expected=albedo.map((n,k)=>n*[.65,.8,.45][k]+[.04,.08,.12][k]*gain),actual=Array.from(image.slice(index*4,index*4+3));
    report.materialPixels.push({pixel:[x,y],uv:[u,v],actual,expected,depth:depth[index]});check('material-srgb-data-uniform-field-oracle-'+report.materialPixels.length,close(actual,expected,.001),report.materialPixels.at(-1));
    check('depth-post-color-oracle-'+report.materialPixels.length,close(Array.from(fog.slice(index*4,index*4+3)),actual.map(n=>n*(1-.08*depth[index])),.00001)&&Math.abs(depth[index]-.35)<1e-6);
  }
  async function coordinates(f,label){const d=await renderer.readSceneDepth(),world=await renderer.readBuffer('user-buffer-view-world'),projection=await renderer.readBuffer('user-buffer-view-projection'),implicit=await renderer.readBuffer('user-color-view-implicit-world'),distances=await renderer.readBuffer('user-color-view-depths'),vp=f.uniform.slice(0,16),inv=inverse(vp),eye=f.uniform.slice(32,35),direction=f.uniform.slice(36,39),length=Math.hypot(...direction),forward=direction.map(n=>-n/length);let valid=0,background=0,maxWorld=0,maxProjection=0,maxDistance=0;
    for(let y=0;y<renderer.height;y++)for(let x=0;x<renderer.width;x++){const i=y*renderer.width+x,k=i*4,u=(x+.5)/renderer.width,v=(y+.5)/renderer.height;
      if(d[i]>=1){background++;if(!close(Array.from(world.slice(k,k+4)),[0,0,0,0],0)||!close(Array.from(projection.slice(k,k+4)),[0,0,0,0],0)||!close(Array.from(implicit.slice(k,k+4)),[0,0,0,0],0)||!close(Array.from(distances.slice(k,k+4)),[0,0,0,0],0))throw new Error('background View outputs must be zero');continue;}
      const homogeneous=transform([u*2-1,v*2-1,d[i],1],inv),p=homogeneous.slice(0,3).map(n=>n/homogeneous[3]),distance=p.reduce((s,n,j)=>s+(n-eye[j])*forward[j],0),clip=transform([...p,1],vp),project=[(clip[0]/clip[3]+1)/2,(clip[1]/clip[3]+1)/2,clip[2]/clip[3],1];
      maxWorld=Math.max(maxWorld,...p.map((n,j)=>Math.abs(world[k+j]-n)),...p.map((n,j)=>Math.abs(implicit[k+j]-n)));maxDistance=Math.max(maxDistance,Math.abs(world[k+3]-distance),Math.abs(implicit[k+3]-distance),Math.abs(distances[k]-distance),Math.abs(distances[k+1]-distance));maxProjection=Math.max(maxProjection,...project.map((n,j)=>Math.abs(projection[k+j]-n)),Math.abs(distances[k+2]-d[i]),Math.abs(distances[k+3]-1));valid++;
    }
    check('view-reconstruct-project-'+label,valid>100&&background>100&&maxWorld<.00003&&maxProjection<.00001&&maxDistance<.00003,{valid,background,maxWorld,maxProjection,maxDistance});
  }
  await coordinates(frame,'orthographic');
  const changed=clone(frame);changed.uniform.splice(0,16,1.1,.12,0,.1,-.08,.9,0,-.07,0,0,.5,.15,-.06,.04,.12,1);changed.uniform.splice(32,3,.3,-.2,4.2);changed.uniform.splice(36,4,-.1,.05,1,0);await renderer.draw(changed);await coordinates(changed,'projective-camera');
  renderer.setUniform('material-field-update','fieldStrength',[.8]);await renderer.draw(frame);values=await field();check('material-field-update-visible-to-fragment',values.every((v,i)=>Math.abs(v-[.08,.16,.24,1][i%4])<1e-6)&&!close(image,await renderer.readBuffer('extracted'),0));
  renderer.setUniform('material-field-update','fieldStrength',[.4]);await renderer.draw(frame);
  const count=report.ownedResources,revision=report.revision,acceptedDepth=await renderer.readSceneDepth(),acceptedWorld=await renderer.readBuffer('user-buffer-view-world'),acceptedColor=await renderer.readBuffer(manifest.plan.output),acceptedField=await field();
  renderer.setUniform('view-depth','rejectFrame',[1]);await reject('post-raster-nan-rejected',()=>renderer.draw(changed),'WEBGPU_AUTHORING_GPU_INVALID');
  check('failed-draw-keeps-accepted-depth-field-view-color',close(acceptedDepth,await renderer.readSceneDepth(),0)&&close(acceptedWorld,await renderer.readBuffer('user-buffer-view-world'),0)&&close(acceptedColor,await renderer.readBuffer(manifest.plan.output),0)&&close(acceptedField,await field(),0)&&count===report.ownedResources&&revision===report.revision);
  renderer.setUniform('view-depth','rejectFrame',[0]);await renderer.draw(frame);check('old-material-recovers-after-failed-draw',close(image,await renderer.readBuffer('extracted'),0));
  const badScene=clone(scene);badScene.materials.find(m=>m.id==='linear').program.fields[0].width=3;
  await reject('scene-field-mismatch-before-allocation',()=>packet(badScene).then(p=>renderer.applyScene(p,manifest,url)),'WEBGPU_MATERIAL_FIELD_BINDING');check('bad-scene-keeps-owner',count===report.ownedResources&&revision===report.revision);
  const singular=clone(frame);singular.uniform.splice(0,16,...Array(16).fill(0));await reject('singular-camera-before-mutation',()=>renderer.draw(singular),'WEBGPU_VIEW_CAMERA');check('singular-camera-keeps-accepted',close(acceptedDepth,await renderer.readSceneDepth(),0)&&count===report.ownedResources);
  const badUrl=new URL('invalid-material-post/authoring.manifest.json',document.baseURI),bad=await (await fetch(badUrl)).json();await reject('invalid-candidate-post-cleans-allocation',()=>renderer.apply(bad,badUrl,frame),'WEBGPU_AUTHORING_GPU_INVALID');check('failed-candidate-keeps-old-depth-and-revision',count===report.ownedResources&&revision===report.revision&&close(acceptedDepth,await renderer.readSceneDepth(),0));
  await renderer.resizeTo(125,83,frame);check('resize-recreates-view-depth-and-fixed-field',renderer.width===125&&renderer.height===83&&(await renderer.readSceneDepth()).length===125*83&&(await field()).length===48&&count===report.ownedResources);await coordinates(frame,'resized');
  await renderer.measure(frame);check('normal-image-readbacks-zero',report.normalPixelReadbacks===0);check('uncaptured-gpu-errors-zero',report.errors.length===0,report.errors);report.liveOwnedResources=report.ownedResources;report.liveLogicalGpuBytes=report.logicalGpuBytes;await renderer.dispose();await renderer.dispose();check('view-material-all-resources-reclaimed',report.ownedResources===0&&report.logicalGpuBytes===0&&report.resourcesAfterDispose===0);
}
