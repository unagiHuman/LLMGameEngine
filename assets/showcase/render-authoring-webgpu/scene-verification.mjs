const clone=x=>structuredClone(x);
const hash=async s=>[...new Uint8Array(await crypto.subtle.digest('SHA-256',new TextEncoder().encode(s)))].map(x=>x.toString(16).padStart(2,'0')).join('');
const packet=async scene=>{const body=JSON.stringify(scene);return {schemaVersion:2,sceneCanonicalJson:body,sceneSha256:await hash(body),scene};};
const decode=c=>c<=.04045?c/12.92:((c+.055)/1.055)**2.4;
const rgba=s=>Uint8Array.from(atob(s),c=>c.charCodeAt(0));
const sample=(texture,u,v)=>{
  const b=rgba(texture.mips[0]),w=texture.width,h=texture.height;
  const index=(x,y)=>{x=texture.address==='Repeat'?(x%w+w)%w:Math.max(0,Math.min(w-1,x));y=texture.address==='Repeat'?(y%h+h)%h:Math.max(0,Math.min(h-1,y));return (y*w+x)*4;};
  const texel=(x,y)=>Array.from(b.slice(index(x,y),index(x,y)+3),n=>decode(n/255));
  if(texture.filter==='Nearest')return texel(Math.floor(u*w),Math.floor(v*h));
  const x=u*w-.5,y=v*h-.5,i=Math.floor(x),j=Math.floor(y),a=x-i,c=y-j;
  return Array.from({length:3},(_,k)=>(1-c)*((1-a)*texel(i,j)[k]+a*texel(i+1,j)[k])+c*((1-a)*texel(i,j+1)[k]+a*texel(i+1,j+1)[k]));
};
export async function verifyScene(renderer,envelope,frame,manifest,url,report,check,reject,close) {
  const scene=envelope.scene,w=renderer.width,h=renderer.height;
  check('scene-two-materials-and-instances',renderer.sceneAssets.materials.size===2&&frame.instances.length===2);
  const image=await renderer.readBuffer('extracted');
  const pixel=(wx,wy)=>{const x=Math.floor((wx+1)*w/2),y=Math.floor((wy+1)*h/2);return {x,y,rgb:Array.from(image.slice((y*w+x)*4,(y*w+x)*4+3))};};
  const left=scene.materials.find(m=>m.id==='nearest').texture,right=scene.materials.find(m=>m.id==='linear').texture;
  const observations=[];
  for(const [wx,wy] of [[-.7,-.15],[-.2,-.15],[-.7,.35],[-.2,.35]]){
    const p=pixel(wx,wy),u=((p.x+.5)/w*2-1+.45)+.5,v=((p.y+.5)/h*2-1-.1)+.5,expected=sample(left,u,v);observations.push({pixel:[p.x,p.y],actual:p.rgb,expected});
    check('nearest-srgb-quadrant-'+observations.length,close(p.rgb,expected,.0007),observations.at(-1));
  }
  const p=pixel(.55-.7/6,-.12-.8/6),u=((p.x+.5)/w*2-1-.55)/.7+.5,v=((p.y+.5)/h*2-1+.12)/.8+.5,expected=sample(right,u,v).map((x,i)=>x*[.4,1,.3][i]);
  check('linear-light-interpolation-and-material-factor',close(p.rgb,expected,.003),{pixel:[p.x,p.y],uv:[u,v],actual:p.rgb,expected});
  for(const m of scene.materials)for(let level=0;level<m.texture.mips.length;level++)check('gpu-uploaded-mip-'+m.id+'-'+level,close(await renderer.readSceneTexture(m.id,level),rgba(m.texture.mips[level]),0));
  check('npot-3x5-full-mip-chain',right.width===3&&right.height===5&&right.mips.length===3);
  const revision=report.revision,sceneRevision=report.sceneRevision,count=report.ownedResources,bytes=report.logicalGpuBytes,history=await renderer.readBuffer('user-history-read-trail');
  const bad=clone(envelope);bad.scene.materials[0].texture.mips[0]='AAAA/w==';await reject('scene-envelope-mutation-rejected',()=>renderer.applyScene(bad,manifest,url),'WEBGPU_SCENE_HASH');
  const corrupt=clone(scene);corrupt.materials[0].texture.contentSha256='0'.repeat(64);await reject('scene-texture-hash-rejected',async()=>renderer.applyScene(await packet(corrupt),manifest,url),'WEBGPU_SCENE_TEXTURE_HASH');
  const absent=clone(scene);absent.frame.instances[0].materialId='missing';await reject('scene-missing-material-rejected',async()=>renderer.applyScene(await packet(absent),manifest,url),'WEBGPU_SCENE_INSTANCE');
  const singular=clone(frame);singular.instances[0].values[0]=0;await reject('scene-singular-dynamic-world-rejected',()=>renderer.draw(singular),'WEBGPU_SCENE_WORLD');
  const invalidUrl=new URL('invalid-geometry/authoring.manifest.json',document.baseURI),invalid=await (await fetch(invalidUrl)).json();
  await reject('scene-gpu-candidate-failure-keeps-old',()=>renderer.applyScene(envelope,invalid,invalidUrl),'WEBGPU_AUTHORING_GPU_INVALID');
  check('scene-failures-preserve-owner-history',report.revision===revision&&report.sceneRevision===sceneRevision&&report.ownedResources===count&&report.logicalGpuBytes===bytes&&close(history,await renderer.readBuffer('user-history-read-trail'),0));
  const owned=clone(envelope);await renderer.applyScene(owned,manifest,url);owned.scene.frame.instances[0].values[28]=0;owned.scene.materials[0].texture.mips[0]='AAAA/w==';
  check('scene-accepted-copy-is-owned',renderer.sceneAssets.scene.frame.instances[0].values[28]===1&&renderer.sceneAssets.scene.materials[0].texture.mips[0]===envelope.scene.materials[0].texture.mips[0]);
  await renderer.draw(frame);check('scene-old-draw-and-new-success-no-errors',report.errors.length===0);
  const dynamic=clone(frame);dynamic.uniform[32]+=.1;dynamic.instances[1].values[12]-=.04;await renderer.draw(dynamic);check('scene-dynamic-camera-instance-frame',report.errors.length===0&&report.historyFrames===3);
  // Shift the static mesh UVs outside [0,1] in a fresh Scene, preserving the same Repeat material.
  const repeated=clone(scene),panel=repeated.meshes.find(m=>m.name==='panel');for(let i=0;i<panel.vertices.length;i+=8){panel.vertices[i+6]+=1;panel.vertices[i+7]+=1;}
  await renderer.applyScene(await packet(repeated),manifest,url);await renderer.draw(frame);const repeatedImage=await renderer.readBuffer('extracted');
  check('scene-repeat-address-one-period',close(image,repeatedImage,.003));
  renderer.setUniform('counter','step',[0,0,0,0]);await renderer.measure(frame);
  check('scene-normal-pixel-readback-zero',report.normalPixelReadbacks===0);check('scene-uncaptured-errors-zero',report.errors.length===0,report.errors);
  report.liveLogicalGpuBytes=report.logicalGpuBytes;report.liveOwnedResources=report.ownedResources;
  await renderer.dispose();await renderer.dispose();check('scene-resources-after-dispose-zero',report.logicalGpuBytes===0&&report.ownedResources===0&&report.resourcesAfterDispose===0);
}
