import {grassPopulationDefinition,validateGrassPopulation} from './webgpu-grass-population.mjs';
import {validateSortedAlphaFrame} from './webgpu-sorted-alpha.mjs';
import { validateMotionFrame } from './webgpu-motion.mjs';
import { currentViewUniforms } from './webgpu-view.mjs';
import { validateLayerFrame } from './webgpu-layers.mjs';
import {validateLightValues,validateLightingData,lightingUniformBytes} from './webgpu-lighting.mjs';
import {validateShadowFrame,shadowKind,shadowUniformValues} from './webgpu-shadows.mjs';
import {meshPositionBounds} from './webgpu-frustum-culling.mjs';
import {validateCrossfadeFrame} from './webgpu-lod-crossfade.mjs';
// Private browser resources exported from the existing C# ForwardScene contract.
export const maximumSceneInstanceCapacity=4096;
export const sceneInstanceCapacity=scene=>scene.instanceCapacity??32;
const finite = x => Number.isFinite(x) && Number.isFinite(Math.fround(x));
const fail = code => new Error(code);
const hash = async bytes => [...new Uint8Array(await crypto.subtle.digest('SHA-256', bytes))].map(x=>x.toString(16).padStart(2,'0')).join('');
const keys = (v, names) => {
  if(!v || typeof v!=='object' || Array.isArray(v) || Object.keys(v).some(k=>!names.includes(k)) || names.some(k=>!(k in v)))throw fail('WEBGPU_SCENE_FIELDS');
};
const id = s => typeof s==='string' && s.length>0 && s.length<=4096;
const numbers = (v,count) => Array.isArray(v) && v.length===count && v.every(finite);
const bytes = s => {
  if(typeof s!=='string'||s.length>5592408||s.length%4||/[^A-Za-z0-9+/=]/.test(s))throw fail('WEBGPU_SCENE_TEXTURE_BYTES');
  try{
    if(typeof Uint8Array.fromBase64==='function'&&typeof Uint8Array.prototype.toBase64==='function'){
      const decoded=Uint8Array.fromBase64(s,{alphabet:'base64',lastChunkHandling:'strict'});
      if(decoded.toBase64()!==s)throw fail('WEBGPU_SCENE_TEXTURE_BYTES');
      return decoded;
    }
    const decoded=atob(s);if(btoa(decoded)!==s)throw fail('WEBGPU_SCENE_TEXTURE_BYTES');
    const result=new Uint8Array(decoded.length);
    for(let i=0;i<decoded.length;i++)result[i]=decoded.charCodeAt(i);
    return result;
  }catch{throw fail('WEBGPU_SCENE_TEXTURE_BYTES');}
};
export async function validateScenePacket(envelope) {
  envelope=structuredClone(envelope);
  keys(envelope,['schemaVersion','sceneCanonicalJson','sceneSha256','scene']);
  if(![2,3,4,5,6,7,8,9,10,11,12,13].includes(envelope.schemaVersion)||typeof envelope.sceneCanonicalJson!=='string'||new TextEncoder().encode(envelope.sceneCanonicalJson).length>134217728||await hash(new TextEncoder().encode(envelope.sceneCanonicalJson))!==envelope.sceneSha256||JSON.stringify(JSON.parse(envelope.sceneCanonicalJson))!==JSON.stringify(envelope.scene))throw fail('WEBGPU_SCENE_HASH');
  const scene=structuredClone(envelope.scene);keys(scene,['meshes','materials','frame',...([6,8,9,10,11,12,13].includes(envelope.schemaVersion)?['instanceCapacity']:[]),...([10,11].includes(envelope.schemaVersion)?['lodCrossfadeEnabled']:[]),...([12,13].includes(envelope.schemaVersion)?['gpuGrassWindEnabled']:[]),...(envelope.schemaVersion===13?['gpuGrassPopulation','gpuGrassPalette']:[])]);
  if([10,11].includes(envelope.schemaVersion)&&scene.lodCrossfadeEnabled!==true)throw fail('WEBGPU_LOD_CROSSFADE');
  if([12,13].includes(envelope.schemaVersion)&&scene.gpuGrassWindEnabled!==true)throw fail('WEBGPU_GRASS_WIND');
  if(!Number.isInteger(sceneInstanceCapacity(scene))||sceneInstanceCapacity(scene)<1||sceneInstanceCapacity(scene)>maximumSceneInstanceCapacity)throw fail('WEBGPU_SCENE_INSTANCE_CAPACITY');
  if(!Array.isArray(scene.meshes)||scene.meshes.length<1||scene.meshes.length>128||!Array.isArray(scene.materials)||scene.materials.length<1||scene.materials.length>128)throw fail('WEBGPU_SCENE_BOUNDS');
  let logicalBytes=sceneInstanceCapacity(scene)*160+(scene.gpuGrassPopulation?grassPopulationDefinition(scene.gpuGrassPopulation).bytes:0),textureBytes=0;const meshes=new Set(),materials=new Set();
  for(const m of scene.meshes){
    if(Object.hasOwn(m,'vertexColors')||Object.hasOwn(m,'vertexAttributes'))throw fail('TARGET_VERTEX_STREAMS_FORWARD');
    keys(m,['name','vertices','indices',...([6,8,9,10,11,12,13].includes(envelope.schemaVersion)?['fixedTopologyMotion']:[])]);
    if([6,8,9,10,11,12,13].includes(envelope.schemaVersion)&&typeof m.fixedTopologyMotion!=='boolean')throw fail('WEBGPU_SCENE_MESH_MOTION');
    if(!id(m.name)||meshes.has(m.name)||!Array.isArray(m.vertices)||m.vertices.length<24||m.vertices.length>65536*8||m.vertices.length%8||!m.vertices.every(finite)||!Array.isArray(m.indices)||m.indices.length<3||m.indices.length>196608||m.indices.length%3||m.indices.some(i=>!Number.isInteger(i)||i<0||i>=m.vertices.length/8))throw fail('WEBGPU_SCENE_MESH');
    for(let i=0;i<m.vertices.length;i+=8){const n=m.vertices.slice(i+3,i+6).reduce((s,x)=>s+x*x,0);if(!finite(n)||n<1e-8)throw fail('WEBGPU_SCENE_NORMAL');}
    meshes.add(m.name);logicalBytes+=m.vertices.length*4+m.indices.length*4+m.vertices.length/8*16;
  }
  for(const m of scene.materials){
    if(Object.hasOwn(m,'vertexColors'))throw fail('TARGET_VERTEX_COLORS_FORWARD');
    keys(m,envelope.schemaVersion>=3?['id','texture','program',...(envelope.schemaVersion>=7?['blend']:[])]:['id','texture']);
    if(!id(m.id)||materials.has(m.id))throw fail('WEBGPU_SCENE_MATERIAL');materials.add(m.id);
    if(envelope.schemaVersion>=7&&!['Opaque','AlphaBlend','AlphaAdditive'].includes(m.blend))throw fail('WEBGPU_SCENE_BLEND');
    let size=await validateTexture(m.texture,true,['AlphaBlend','AlphaAdditive'].includes(m.blend));textureBytes+=size;logicalBytes+=size;
    if(m.program){const p=m.program;keys(p,['id','contentSha256','staticContentSha256','uniformDataBase64','textures','fields',...(Object.hasOwn(p,'shadows')?['shadows']:[]),...(Object.hasOwn(p,'lighting')?['lighting']:[])]);
      if(!id(p.id)||!Array.isArray(p.textures)||p.textures.length>4||!Array.isArray(p.fields)||p.fields.length>4)throw fail('WEBGPU_MATERIAL_BINDING');
      p.uniformBytes=bytes(p.uniformDataBase64);if(![320,384].includes(p.uniformBytes.length))throw fail('WEBGPU_MATERIAL_UNIFORM_ABI');
      p.uniformValues=new Float32Array(p.uniformBytes.buffer);if(!p.uniformValues.every(finite))throw fail('WEBGPU_MATERIAL_UNIFORM_ABI');logicalBytes+=p.uniformBytes.length;
      if(p.lighting!==undefined){
        const l=p.lighting;keys(l,['definition','contentSha256','uniformDataBase64']);if(![9,10,11,12,13].includes(envelope.schemaVersion))throw fail('WEBGPU_MATERIAL_LIGHTING_BINDING');
        l.uniformBytes=bytes(l.uniformDataBase64);await validateLightingData(l.definition,l.uniformBytes,l.contentSha256);logicalBytes+=l.uniformBytes.length;
      }
      const names=new Set();for(const item of p.textures){keys(item,['name','texture']);if(!id(item.name)||names.has(item.name))throw fail('WEBGPU_MATERIAL_TEXTURE_BINDING');names.add(item.name);size=await validateTexture(item.texture,false);logicalBytes+=size;textureBytes+=size;}
      names.clear();for(const f of p.fields){keys(f,['name','resource','width','height','filter','address']);if(!id(f.name)||names.has(f.name)||!id(f.resource)||!Number.isInteger(f.width)||!Number.isInteger(f.height)||f.width<1||f.height<1||f.width>512||f.height>512||!['Nearest','Linear'].includes(f.filter)||!['Clamp','Repeat'].includes(f.address))throw fail('WEBGPU_MATERIAL_FIELD_BINDING');names.add(f.name);}
    }
  }
  for(const m of scene.materials)if(m.program?.shadows!==undefined){const p=m.program;if(![6,8,9,10,11,12,13].includes(envelope.schemaVersion)||!Array.isArray(p.shadows)||p.shadows.length!==1)throw fail('WEBGPU_MATERIAL_SHADOW_BINDING');for(const s of p.shadows){keys(s,['name','resource','uniformDataBase64']);if(!id(s.name)||!id(s.resource))throw fail('WEBGPU_MATERIAL_SHADOW_BINDING');s.uniformBytes=bytes(s.uniformDataBase64);if(![80,384].includes(s.uniformBytes.length)||!new Float32Array(s.uniformBytes.buffer).every(finite))throw fail('WEBGPU_MATERIAL_SHADOW_BINDING');logicalBytes+=s.uniformBytes.length;}}
  if(textureBytes>67108864||logicalBytes>67108864)throw fail('WEBGPU_SCENE_BUDGET');
  const f=scene.frame,motion=[4,11].includes(envelope.schemaVersion)||[5,6].includes(envelope.schemaVersion)&&Object.hasOwn(f,'motion'),shadow=envelope.schemaVersion===5||[6,8,9,10,11,12,13].includes(envelope.schemaVersion)&&Object.hasOwn(f,'shadow');
  keys(f,['uniform','clear','instances',...(motion?['motion']:[]),...(shadow?['shadow']:[])]);
  if(shadow){keys(f.shadow,['sceneId','selectionView']);if(typeof f.shadow.sceneId!=='string'||!/^[a-zA-Z0-9_-]{1,64}$/.test(f.shadow.sceneId)||f.shadow.selectionView!==null&&!numbers(f.shadow.selectionView,16))throw fail('WEBGPU_SCENE_SHADOW');}
  if(!numbers(f.uniform,52)||f.uniform[48]!==0||!numbers(f.clear,4)||!Array.isArray(f.instances)||f.instances.length<1||f.instances.length>sceneInstanceCapacity(scene))throw fail('WEBGPU_SCENE_FRAME');
  const objects=new Set();for(const i of f.instances){
    if(Object.hasOwn(i,'instanceColor')||Object.hasOwn(i,'instanceAttributes')||Object.hasOwn(i,'batchInstance'))throw fail('TARGET_INSTANCE_STREAMS_FORWARD');
    keys(i,['meshId','materialId','objectId','values',...(motion?['sourceEntityId','motionIdentity']:[]),...(shadow?['castShadow']:[]),...(scene.lodCrossfadeEnabled?['crossfade']:[])]);
    if(shadow&&typeof i.castShadow!=='boolean')throw fail('WEBGPU_SCENE_SHADOW');
    if(!meshes.has(i.meshId)||!materials.has(i.materialId)||!Number.isInteger(i.objectId)||i.objectId<1||i.objectId>0xffffffff||objects.has(i.objectId)||!numbers(i.values,40)||i.values.slice(28,31).some(v=>v<0||v>1)||(i.values[31]<0||i.values[31]>1||i.values[31]!==1&&!['AlphaBlend','AlphaAdditive'].includes(scene.materials.find(m=>m.id===i.materialId)?.blend))||i.values[32]<0||i.values[32]>1||i.values[33]<.045-1e-7||i.values[33]>1)throw fail('WEBGPU_SCENE_INSTANCE');objects.add(i.objectId);
  }
  validateForwardFrame(f,scene.materials,sceneInstanceCapacity(scene),scene.gpuGrassWindEnabled===true);validateCrossfadeFrame(f,scene);if(motion)validateMotionFrame(f);return {scene,logicalBytes,sha256:envelope.sceneSha256};
}

export async function validateTexture(t,base,allowAlpha=false){
  keys(t,['width','height','colorSpace','filter','address','contentSha256','mips']);
  if(!Number.isInteger(t.width)||!Number.isInteger(t.height)||t.width<1||t.height<1||t.width>1024||t.height>1024||!(base?t.colorSpace==='Srgb':['Srgb','Data'].includes(t.colorSpace))||!['Nearest','Linear'].includes(t.filter)||!['Clamp','Repeat'].includes(t.address)||!Array.isArray(t.mips)||t.mips.length<1||t.mips.length>11)throw fail('WEBGPU_SCENE_TEXTURE');
  const decoded=[];let w=t.width,h=t.height,size=0;
  for(let level=0;level<t.mips.length;level++){
    if(level>0&&w===1&&h===1)throw fail('WEBGPU_SCENE_MIPS');if(level){w=Math.max(1,w>>1);h=Math.max(1,h>>1);}
    const rgba=bytes(t.mips[level]);if(rgba.length!==w*h*4)throw fail('WEBGPU_SCENE_MIPS');
    if(base&&!allowAlpha)for(let i=3;i<rgba.length;i+=4)if(rgba[i]!==255)throw fail('WEBGPU_SCENE_TEXTURE_ALPHA');decoded.push(rgba);size+=rgba.length;
  }
  if(t.mips.length>1&&(w!==1||h!==1))throw fail('WEBGPU_SCENE_MIPS');
  const content=new Uint8Array(24+size),header=new DataView(content.buffer);
  [2,t.width,t.height,t.colorSpace==='Data'?1:0,t.filter==='Linear'?1:0,t.address==='Repeat'?1:0].forEach((v,i)=>header.setInt32(i*4,v,true));
  let offset=24;for(const rgba of decoded){content.set(rgba,offset);offset+=rgba.length;}if(await hash(content)!==t.contentSha256)throw fail('WEBGPU_SCENE_TEXTURE_HASH');t.decoded=decoded;return size;
}

export function validateSceneAgainstPlan(scene,manifest){
  validateGrassFrame(scene.frame,scene,manifest);
  validateCrossfadeFrame(scene.frame,scene,manifest);
  validateSortedAlphaFrame(scene,manifest);
  for(const mesh of scene.meshes)if(mesh.fixedTopologyMotion){
    if(!manifest.gbuffer?.deformationResourceId||!manifest.passes.some(p=>p.motionTableBinding!==undefined)||scene.frame.instances.filter(i=>i.meshId===mesh.name).length!==1
      ||manifest.plan.geometryInputs?.some(g=>g.meshId===mesh.name))throw fail('WEBGPU_CPU_DEFORMATION_CONTRACT');
  }
  if(manifest.gbuffer)currentViewUniforms(scene.frame,1,1);
  if(manifest.passes.some(p=>p.motionTableBinding!==undefined)){validateMotionFrame(scene.frame);currentViewUniforms(scene.frame,1,1);}
  validateWorldGridScene(scene,manifest.plan);
  validateLayerFrame(scene.frame,manifest.plan.layers);
  validateShadowFrame(scene.frame,scene,manifest);
  for(const material of scene.materials){if(!material.program)continue;const p=material.program,m=(manifest.materialPrograms||[]).find(m=>m.id===p.id);
    if(m?.artifact?.sourceBindingAbi?.endsWith(':engine-masked-surface-v1')&&scene.frame.instances.some(i=>i.materialId===material.id&&i.castShadow)&&!m.maskedShadowArtifact)throw fail('WEBGPU_MASKED_SHADOW_REQUIRED');
    if(!m||p.uniformBytes.length!==m.uniformByteCount||p.textures.length!==m.textures.length||p.fields.length!==m.fields.length)throw fail('WEBGPU_MATERIAL_PROGRAM_BINDING');
    for(let i=0;i<m.uniforms.length;i++){const u=m.uniforms[i];if(u.type==='Bool'&&![0,1].includes(p.uniformValues[i*4]))throw fail('WEBGPU_MATERIAL_UNIFORM_ABI');for(let k=u.count;k<4;k++)if(p.uniformValues[i*4+k]!==0)throw fail('WEBGPU_MATERIAL_UNIFORM_ABI');}
    for(let i=0;i<m.textures.length;i++){const r=m.textures[i],t=p.textures.find(t=>t.name===r.name)?.texture;if(!t||t.colorSpace!==(r.semantic==='LinearColor'?'Srgb':'Data'))throw fail('WEBGPU_MATERIAL_TEXTURE_BINDING');const v=p.uniformValues.slice(64+i*4,68+i*4);if(v[0]!==t.mips.length||v[1]!==Number(t.filter==='Linear')||v[2]!==Number(t.address==='Repeat')||v[3]!==0)throw fail('WEBGPU_MATERIAL_TEXTURE_ABI');}
    for(let i=0;i<m.fields.length;i++){const f=p.fields.find(f=>f.name===m.fields[i]),r=(manifest.plan.materialInputs||[]).find(r=>r.programId===p.id&&r.sampleName===m.fields[i]);if(!f||!r||['resource','width','height','filter','address'].some(k=>f[k]!==r[k]))throw fail('WEBGPU_MATERIAL_FIELD_BINDING');const v=p.uniformValues.slice(80+i*4,84+i*4);if(v[0]!==f.width||v[1]!==f.height||v[2]!==Number(f.filter==='Linear')||v[3]!==Number(f.address==='Repeat'))throw fail('WEBGPU_MATERIAL_FIELD_ABI');}
    if(!!p.lighting!==!!m.lightingUniformByteCount)throw fail('WEBGPU_MATERIAL_LIGHTING_BINDING');
    if(p.lighting)validateLightValues(p.lighting.definition,manifest,null,p.shadows||[]);
    if((p.shadows?.length||0)!==(m.shadows?.length||0))throw fail('WEBGPU_MATERIAL_SHADOW_BINDING');
    for(const s of p.shadows||[]){const r=m.shadows.find(r=>r.name===s.name),owned=manifest.shadows?.find(a=>a.resource===s.resource);if(!r||!owned||p.lighting&&!p.lighting.definition.lights.some(l=>l.id===owned.declaration.lightId&&l.type==='Directional'&&l.castShadow)||r.kind!==shadowKind(owned.declaration)||s.uniformBytes.length!==m.shadowUniformByteCount||s.uniformBytes.length!==owned.uniformByteCount||s.uniformBytes.some((v,i)=>v!==new Uint8Array(new Float32Array(shadowUniformValues(owned.declaration,p.lighting?p.lighting.definition.lights.findIndex(l=>l.id===owned.declaration.lightId):-1)).buffer)[i]))throw fail('WEBGPU_MATERIAL_SHADOW_BINDING');}
  }
}

export function validateWorldGridPlan(plan){
  for(const geometry of plan.geometryInputs||[]){
    const grid=geometry.worldGrid;if(grid===null||grid===undefined)continue;
    const buffer=plan.buffers?.find(b=>b.resource===geometry.resource),w=grid.width,h=grid.height;
    if(Object.keys(grid).sort().join(',')!=='height,objectId,width'||!Number.isInteger(w)||w<2||w>256||!Number.isInteger(h)||h<2||h>512
      ||w*h>65536||6*(w-1)*(h-1)>196608||!Number.isInteger(grid.objectId)||grid.objectId<1||grid.objectId>0xffffffff
      ||!buffer||buffer.format!=='Rgba32Float'||buffer.lifetime!=='Retained'||buffer.extent.width!==w*2||buffer.extent.height!==h)
      throw fail('WEBGPU_WORLD_GRID_LAYOUT');
  }
}
export function validateWorldGridFrame(frame,geometryInputs){
  for(const geometry of geometryInputs||[]){
    const grid=geometry.worldGrid;if(!grid)continue;
    const instances=frame.instances.filter(i=>i.meshId===geometry.meshId),i=instances[0];
    if(instances.length!==1||i.objectId!==grid.objectId||i.values.slice(0,16).some((v,k)=>Math.fround(v)!==Number(k%5===0)))
      throw fail('WEBGPU_WORLD_GRID_IDENTITY_INSTANCE');
  }
}
export function validateWorldGridScene(scene,plan){
  validateWorldGridPlan(plan);validateWorldGridFrame(scene.frame,plan.geometryInputs);
  for(const geometry of plan.geometryInputs||[]){
    const grid=geometry.worldGrid;if(!grid)continue;
    validateWorldGridMesh(scene.meshes.find(m=>m.name===geometry.meshId),grid.width,grid.height);
  }
}
function validateWorldGridMesh(mesh,w,h){
    if(!mesh||mesh.vertices.length!==w*h*8||mesh.indices.length!==6*(w-1)*(h-1))throw fail('WEBGPU_WORLD_GRID_TOPOLOGY');
    for(let i=0;i<w*h;i++)if(Math.fround(mesh.vertices[i*8+6])!==Math.fround((i%w)/(w-1))
      ||Math.fround(mesh.vertices[i*8+7])!==Math.fround(Math.floor(i/w)/(h-1)))throw fail('WEBGPU_WORLD_GRID_UV');
    let offset=0;for(let y=0;y<h-1;y++)for(let x=0;x<w-1;x++){
      const a=y*w+x,b=a+w;for(const index of [a,b,a+1,a+1,b,b+1])if(mesh.indices[offset++]!==index)throw fail('WEBGPU_WORLD_GRID_TOPOLOGY');
    }
}

// C# generates inverse-transpose Normal values. Handwritten dynamic packets must retain that ABI.
export function validateForwardFrame(f,materials,capacity=32,grass=false) {
  if(!f||!numbers(f.uniform,52)||f.uniform[48]!==0||!numbers(f.clear,4)||!Array.isArray(f.instances)||f.instances.length>capacity)throw fail('WEBGPU_SCENE_FRAME');
  const u=f.uniform.map(Math.fround),squared=offset=>u.slice(offset,offset+3).reduce((s,x)=>s+x*x,0);
  if(grass&&(u[50]<0||u[50]>=256||!Number.isInteger(u[50]*64)))throw fail('WEBGPU_GRASS_CLOCK');
  if(!finite(squared(36))||!finite(squared(40))||squared(36)<1e-8||squared(40)<1e-8||![0,1].includes(u[39])||u[35]<=0||u[35]>10000||u.slice(43,48).some(x=>x<0||x>10000))throw fail('WEBGPU_SCENE_CAMERA');
  const ids=new Set();for(const i of f.instances){
    if(!numbers(i.values,40))throw fail('WEBGPU_SCENE_INSTANCE');const v=i.values.map(Math.fround);if(!Number.isInteger(i.objectId)||i.objectId<1||i.objectId>0xffffffff||ids.has(i.objectId)||v.slice(28,31).some(x=>x<0||x>1)||(v[31]<0||v[31]>1||v[31]!==1&&!['AlphaBlend','AlphaAdditive'].includes(materials.find(m=>m.id===i.materialId)?.blend))||v[32]<0||v[32]>1||v[33]<.045-1e-7||v[33]>1)throw fail('WEBGPU_SCENE_INSTANCE');ids.add(i.objectId);
    const a=Array.from({length:4},(_,r)=>[...v.slice(r*4,r*4+4),...Array.from({length:4},(_,c)=>r===c?1:0)]);
    for(let c=0;c<4;c++){let pivot=c;for(let r=c+1;r<4;r++)if(Math.abs(a[r][c])>Math.abs(a[pivot][c]))pivot=r;if(a[pivot][c]===0)throw fail('WEBGPU_SCENE_WORLD');[a[c],a[pivot]]=[a[pivot],a[c]];const scale=a[c][c];for(let j=0;j<8;j++)a[c][j]/=scale;for(let r=0;r<4;r++)if(r!==c){const k=a[r][c];for(let j=0;j<8;j++)a[r][j]-=k*a[c][j];}}
    if([19,23].some(k=>v[k]!==0)||(grass?![0,1].includes(v[27]):v[27]!==0))throw fail('WEBGPU_SCENE_NORMAL_WORLD');
    const material=materials.find(m=>m.id===i.materialId);if(!material||v[34]!==Number(material.texture.filter==='Linear')||v[35]!==Number(material.texture.address==='Repeat'))throw fail('WEBGPU_SCENE_MATERIAL');
    if(['AlphaBlend','AlphaAdditive'].includes(material.blend)&&([3,7,11].some(k=>v[k]!==0)||v[15]!==1))throw fail('WEBGPU_SCENE_ALPHA_AFFINE_WORLD');
  }
}

const grassMeshProofs=new WeakSet();
export function validateGrassFrame(frame,scene,manifest){validateGrassPopulation(scene,manifest,frame);
  if(!scene?.gpuGrassWindEnabled)return;
  if(manifest.gbuffer?.layout?.id!=='surface-standard-half'||manifest.passes.some(p=>p.motionTableBinding!==undefined)||manifest.plan.layers?.length||manifest.plan.geometryInputs?.length)throw fail('WEBGPU_GRASS_PIPELINE');
  for(const x of frame.instances){if(x.values[27]!==1)continue;
    const material=scene.materials.find(m=>m.id===x.materialId),program=manifest.plan.materialPrograms?.find(p=>p.id===material?.program?.id),mesh=scene.meshes.find(m=>m.name===x.meshId),v=x.values;
    if(!program?.fragment.entryPoint.startsWith('engineMasked_shadowCaster_gpuGrass_')||[3,7,11].some(i=>v[i]!==0)||v[15]!==1||!mesh||mesh.fixedTopologyMotion)throw fail('WEBGPU_GRASS_MATERIAL');
    if(!grassMeshProofs.has(mesh)){const vertices=mesh.vertices;let lo=false,hi=false;
      for(let i=0;i<vertices.length;i+=8){const [x,y,z]=vertices.slice(i,i+3);if(y<0||y>1||Math.abs(x)>.6500001||Math.abs(z)>.6500001)throw fail('WEBGPU_GRASS_MESH');lo||=Math.abs(x+.65)<1e-6&&y===0&&Math.abs(z+.65)<1e-6;hi||=Math.abs(x-.65)<1e-6&&y===1&&Math.abs(z-.65)<1e-6;}
      if(!lo||!hi)throw fail('WEBGPU_GRASS_BOUNDS');grassMeshProofs.add(mesh);
    }
  }
}

// These payloads belong to immutable private copies, never to an author's arrays.
// Upload views are not exposed through scene definitions or Motion diagnostics.
const preparedMeshes=new WeakMap(),ownedMeshIndices=new WeakSet(),ownedIndexMaximum=new WeakMap();
const littleEndianHost=new Uint8Array(new Uint32Array([0x01020304]).buffer)[0]===4;
function meshPayload(definition,vertex=null,index=null){
  vertex??=new Float32Array(definition.vertices);index??=new Uint32Array(definition.indices);
  return {vertex,index,motion:null};
}
function ownMeshDefinition(definition,vertices=definition.vertices.slice(),indices=definition.indices.slice(),vertex=null,index=null){
  Object.freeze(vertices);Object.freeze(indices);ownedMeshIndices.add(indices);
  // Only this immutable private copy may carry a proof. A mesh ID/hash or a caller's
  // frozen/reference-identical array is insufficient. Keep range checks for new vertex counts.
  if(!ownedIndexMaximum.has(indices)){
    let maximum=-1,valid=true;
    for(const value of indices){if(!Number.isInteger(value)||value<0){valid=false;break;}maximum=Math.max(maximum,value);}
    if(valid)ownedIndexMaximum.set(indices,maximum);
  }
  const owned=Object.freeze({...definition,vertices,indices});preparedMeshes.set(owned,meshPayload(owned,vertex,index));return owned;
}
const rawBytes=data=>new Uint8Array(data.buffer,data.byteOffset,data.byteLength);

export class WebGpuSceneResources {
  #worldGridProofs=new WeakMap();
  constructor(host,validated){this.host=host;this.scene={...validated.scene,meshes:validated.scene.meshes.map(m=>ownMeshDefinition(m))};this.logicalBytes=validated.logicalBytes;this.sha256=validated.sha256;this.resources=new Set();this.materials=new Map();this.meshes=[];this.motionMeshHashes=new Map();this.indexHashes=new Map();this.meshDefinitions=new Map(this.scene.meshes.map(m=>[m.name,m]));}
  cpuDeformationSnapshot(definition){
    const payload=preparedMeshes.get(definition);if(!payload)return null;
    if(!payload.motion){const positions=new Array(definition.vertices.length/8*3);for(let v=0;v<definition.vertices.length;v+=8)for(let c=0;c<3;c++)positions[v/8*3+c]=Math.fround(definition.vertices[v+c]);payload.motion=Object.freeze({positions:Object.freeze(positions),indices:definition.indices});}
    return payload.motion;
  }
  sameCpuDeformationIndices(a,b){return a===b&&ownedMeshIndices.has(a);}
  validateWorldGrids(frame,plan,definitions=this.meshDefinitions){
    // Plan layout and this frame's object/world identity remain live checks.
    validateWorldGridPlan(plan);validateWorldGridFrame(frame,plan.geometryInputs);
    for(const geometry of plan.geometryInputs||[]){
      const grid=geometry.worldGrid;if(!grid)continue;
      const mesh=definitions.get(geometry.meshId),proof=mesh&&this.#worldGridProofs.get(mesh);
      if(proof?.width===grid.width&&proof.height===grid.height)continue;
      validateWorldGridMesh(mesh,grid.width,grid.height);
      if(preparedMeshes.has(mesh))this.#worldGridProofs.set(mesh,{width:grid.width,height:grid.height});
    }
  }
  own(r,n){this.resources.add(r);return this.host.own(r,false,n);}
  buffer(label,data,usage){const b=this.own(this.host.device.createBuffer({label,size:data.byteLength,usage:usage|GPUBufferUsage.COPY_DST}),data.byteLength);try{this.host.device.queue.writeBuffer(b,0,data);return b;}catch(error){this.release(b);throw error;}}
  texture(label,t){const texture=this.own(this.host.device.createTexture({label,size:[t.width,t.height],mipLevelCount:t.mips.length,format:'rgba8unorm',usage:GPUTextureUsage.TEXTURE_BINDING|GPUTextureUsage.COPY_DST|GPUTextureUsage.COPY_SRC}),t.decoded.reduce((n,b)=>n+b.length,0));for(let level=0;level<t.decoded.length;level++){const w=Math.max(1,t.width>>level),h=Math.max(1,t.height>>level);this.host.device.queue.writeTexture({texture,mipLevel:level},t.decoded[level],{bytesPerRow:w*4},[w,h]);}return texture;}
  async initialize(){
    const {device}=this.host;
    this.instances=this.buffer('declared-scene-instances',new Float32Array(sceneInstanceCapacity(this.scene)*40),GPUBufferUsage.VERTEX);
    for(const m of this.scene.meshes){const {vertex:v,index:i}=preparedMeshes.get(m),data=new Uint8Array(v.byteLength+i.byteLength);data.set(rawBytes(v));data.set(rawBytes(i),v.byteLength);this.motionMeshHashes.set(m.name,await hash(data));this.indexHashes.set(m.name,await hash(rawBytes(i)));}
    for(const m of this.scene.meshes)this.meshes.push(this.createMesh(m));
    for(const m of this.scene.materials){const t=m.texture;
      // The shared material wrapper decodes raw texels before float interpolation.
      const texture=this.texture(m.id+'-base-srgb',t);
      const filter=t.filter==='Linear'?'linear':'nearest',address=t.address==='Repeat'?'repeat':'clamp-to-edge';
      const sampler=device.createSampler({minFilter:filter,magFilter:filter,mipmapFilter:filter,addressModeU:address,addressModeV:address,lodMaxClamp:t.mips.length-1});
      const group=device.createBindGroup({layout:this.host.forward.getBindGroupLayout(1),entries:[{binding:0,resource:texture.createView()},...(this.host.materialSamplerActive?[{binding:1,resource:sampler}]:[])]});
      const program=m.program?{definition:m.program,uniform:this.buffer(m.id+'-material-uniform',m.program.uniformBytes,GPUBufferUsage.UNIFORM),textures:new Map(m.program.textures.map(t=>[t.name,this.texture(m.id+'-'+t.name,t.texture)])),lighting:m.program.lighting?this.buffer(m.id+'-material-lights',m.program.lighting.uniformBytes,GPUBufferUsage.UNIFORM):null,shadowUniform:m.program.shadows?.length?this.buffer(m.id+'-material-shadow',m.program.shadows[0].uniformBytes,GPUBufferUsage.UNIFORM):null}:null;
      this.materials.set(m.id,{group,texture,sampler,definition:t,program});
    }
    await device.queue.onSubmittedWorkDone();return this;
  }
  createMesh(m){
    const partial=[];
    try{
      const payload=preparedMeshes.get(m)||meshPayload(m);
      const vertex=this.buffer(m.name+'-vertices',payload.vertex,GPUBufferUsage.VERTEX);partial.push(vertex);
      const index=this.buffer(m.name+'-indices',payload.index,GPUBufferUsage.INDEX);partial.push(index);
      const previousWorld=this.buffer(m.name+'-previous-world',new Float32Array(m.vertices.length/8*4),GPUBufferUsage.VERTEX|(this.host.options?.geometryTopologyLod===true?GPUBufferUsage.STORAGE:0));partial.push(previousWorld);
      return {name:m.name,vertexCount:m.vertices.length/8,count:m.indices.length,vertex,index,previousWorld,
        previousWorldZeroState:{buffer:previousWorld,zero:true},bounds:meshPositionBounds(m.vertices)};
    }catch(error){for(const resource of partial)this.release(resource);throw error;}
  }
  release(resource){resource.destroy();this.resources.delete(resource);this.host.owned.delete(resource);this.host.resourceBytes.delete(resource);}
  async stageMeshes(updates=[],timing=null){
    timing?.detail('mesh-decode-validate');
    if(!Array.isArray(updates)||updates.length>128)throw fail('WEBGPU_SCENE_MESH_UPDATES');
    const seen=new Set(),staged=[],payloads=[],owned=[];let updateBytes=0;
    // Validate the complete private payload before writing a candidate buffer.
    for(const patch of structuredClone(updates)){
      keys(patch,['meshId','vertexCount','vertexBytesBase64','indexSha256']);const accepted=this.meshDefinitions.get(patch.meshId);
      if(!accepted||seen.has(patch.meshId))throw fail('WEBGPU_SCENE_MESH_UPDATES');seen.add(patch.meshId);
      if(!Number.isInteger(patch.vertexCount)||patch.vertexCount<3||patch.vertexCount>65536||patch.indexSha256!==this.indexHashes.get(patch.meshId)
        ||accepted.fixedTopologyMotion&&patch.vertexCount!==accepted.vertices.length/8
        ||typeof patch.vertexBytesBase64!=='string'||patch.vertexBytesBase64.length>2796204)throw fail('WEBGPU_SCENE_MESH_TOPOLOGY');
      const decoded=bytes(patch.vertexBytesBase64);if(decoded.byteLength!==patch.vertexCount*32)throw fail('WEBGPU_SCENE_MESH_BYTES');
      const data=new DataView(decoded.buffer,decoded.byteOffset,decoded.byteLength),vertices=new Array(decoded.byteLength/4);
      // getFloat32 already gives an exactly representable f32. Inspect every component;
      // avoid another complete callback/fround pass over the same private values.
      for(let i=0;i<vertices.length;i++){const value=data.getFloat32(i*4,true);if(!Number.isFinite(value))throw fail('WEBGPU_SCENE_MESH');vertices[i]=value;}
      const acceptedPayload=preparedMeshes.get(accepted),indices=acceptedPayload&&ownedMeshIndices.has(accepted.indices)?accepted.indices:accepted.indices.slice();
      const m={...accepted,vertices,indices};
      const maximum=ownedIndexMaximum.get(m.indices);
      if(!Array.isArray(m.vertices)||m.vertices.length<24||m.vertices.length>65536*8||m.vertices.length%8
        ||!Array.isArray(m.indices)||m.indices.length<3||m.indices.length>196608||m.indices.length%3
        ||(maximum===undefined?m.indices.some(i=>!Number.isInteger(i)||i<0||i>=m.vertices.length/8):maximum>=m.vertices.length/8))throw fail('WEBGPU_SCENE_MESH');
      for(let i=0;i<m.vertices.length;i+=8){const squared=((0+Math.fround(m.vertices[i+3])**2)+Math.fround(m.vertices[i+4])**2)+Math.fround(m.vertices[i+5])**2;if(!finite(squared)||squared<1e-8)throw fail('WEBGPU_SCENE_NORMAL');}
      updateBytes+=decoded.byteLength;if(updateBytes>16777216)throw fail('WEBGPU_SCENE_MESH_UPDATE_BUDGET');staged.push({definition:m});
      const vertex=littleEndianHost&&decoded.byteOffset%4===0?new Float32Array(decoded.buffer,decoded.byteOffset,decoded.byteLength/4):new Float32Array(vertices);
      payloads.push({vertex,index:acceptedPayload?.index||new Uint32Array(indices)});
    }
    timing?.detail('mesh-candidate-budget');
    const current=new Map(this.meshDefinitions);for(const patch of staged)current.set(patch.definition.name,patch.definition);
    const total=[...current.values()].reduce((sum,m)=>sum+(m.vertices.length+m.indices.length)*4,0);
    if(total>67108864)throw fail('WEBGPU_SCENE_BUDGET');
    const candidateBytes=staged.reduce((sum,p)=>sum+(p.definition.vertices.length+p.definition.indices.length)*4+p.definition.vertices.length/8*16,0);
    const tracked=[...this.host.resourceBytes.values()].reduce((sum,n)=>sum+n,0),cap=this.host.authoring?.manifest.transactionOwnedByteBudget;
    if(cap!==undefined&&tracked+candidateBytes>cap)throw fail('WEBGPU_AUTHORING_OWNER_BUDGET');
    try{
      for(let n=0;n<staged.length;n++){timing?.detail('mesh-owned-definition');const patch=staged[n],source=patch.definition,payload=payloads[n],m=ownMeshDefinition(source,source.vertices,source.indices,payload.vertex,payload.index);patch.definition=m;current.set(m.name,m);const old=this.meshes.find(x=>x.name===m.name),data=payload.vertex,index=payload.index;
        timing?.detail('mesh-gpu-create-upload');
        const candidate=this.createMesh(m);owned.push(...[candidate.vertex,candidate.index,candidate.previousWorld]);patch.resource=candidate;patch.previous=old;
        timing?.detail('mesh-content-sha');
        const combined=new Uint8Array(data.byteLength+index.byteLength);combined.set(rawBytes(data));combined.set(rawBytes(index),data.byteLength);patch.hash=await hash(combined);
      }
      timing?.detail('mesh-candidate-return');
      return {definitions:current,meshes:this.meshes.map(m=>staged.find(p=>p.definition.name===m.name)?.resource||m),
        hashes:new Map([...this.motionMeshHashes,...staged.map(p=>[p.definition.name,p.hash])]),staged,owned};
    }catch(error){for(const patch of staged)preparedMeshes.delete(patch.definition);for(const resource of owned)this.release(resource);this.host.memory();throw error;}
  }
  commitMeshes(candidate){
    for(const patch of candidate.staged){const old=this.meshDefinitions.get(patch.definition.name);this.#worldGridProofs.delete(old);preparedMeshes.delete(old);this.meshDefinitions.set(patch.definition.name,patch.definition);this.motionMeshHashes.set(patch.definition.name,patch.hash);for(const resource of [patch.previous.vertex,patch.previous.index,patch.previous.previousWorld])this.release(resource);}
    this.meshes=candidate.meshes;this.scene.meshes=[...this.meshDefinitions.values()];this.host.memory();
  }
  rollbackMeshes(candidate){for(const patch of candidate.staged){this.#worldGridProofs.delete(patch.definition);preparedMeshes.delete(patch.definition);}for(const resource of candidate.owned)this.release(resource);this.host.memory();}
  async dispose(){if(this.disposed)return;this.disposed=true;try{await this.host.device.queue.onSubmittedWorkDone();}finally{this.#worldGridProofs=new WeakMap();for(const definition of this.meshDefinitions.values())preparedMeshes.delete(definition);for(const r of this.resources){r.destroy();this.host.owned.delete(r);this.host.resourceBytes.delete(r);}this.resources.clear();this.host.memory();}}
}
