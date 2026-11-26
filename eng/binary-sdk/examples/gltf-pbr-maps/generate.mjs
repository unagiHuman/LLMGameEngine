import {mkdirSync,writeFileSync} from 'node:fs';
import {join} from 'node:path';
import {deflateSync} from 'node:zlib';

if (process.argv.length !== 3) throw Error('Pass a new fixture directory.');
const output = process.argv[2];
mkdirSync(output);

const side = 128;
const pngSignature = Buffer.from([137,80,78,71,13,10,26,10]);
function crc32(bytes) {
  let result = 0xffffffff;
  for (const byte of bytes) {
    result ^= byte;
    for (let bit = 0; bit < 8; bit++) result = (result >>> 1) ^ ((result & 1) ? 0xedb88320 : 0);
  }
  return (result ^ 0xffffffff) >>> 0;
}
function chunk(name, body) {
  const data = Buffer.alloc(12 + body.length);
  data.writeUInt32BE(body.length);
  data.write(name, 4);
  body.copy(data, 8);
  data.writeUInt32BE(crc32(data.subarray(4, 8 + body.length)), 8 + body.length);
  return data;
}
function png(pixel) {
  const raw = Buffer.alloc((1 + 4*side)*side);
  for (let y=0;y<side;y++) for (let x=0;x<side;x++) {
    const i=y*(1+4*side) + 1+x*4;
    raw.set(pixel(x,y).map(v=>Math.round(v)), i);
  }
  const ihdr = Buffer.alloc(13);
  ihdr.writeUInt32BE(side); ihdr.writeUInt32BE(side,4); ihdr[8]=8; ihdr[9]=6;
  return Buffer.concat([pngSignature,chunk('IHDR',ihdr),chunk('IDAT',deflateSync(raw)),chunk('IEND',Buffer.alloc(0))]);
}

const bin=[], views=[], accessors=[];
let length=0;
function align() {
  const padding=(4-length%4)%4;
  if(padding) { bin.push(Buffer.alloc(padding)); length+=padding; }
}
function append(data,target) {
  align();
  const offset=length;
  bin.push(data); length+=data.length;
  return views.push({buffer:0,byteOffset:offset,byteLength:data.length,...(target?{target}:{})})-1;
}
function floatBuffer(values) {
  const bytes=Buffer.alloc(4*values.length);
  values.forEach((value,i)=>bytes.writeFloatLE(value,4*i));
  return bytes;
}
function floats(values,type,size,target,bounds={}) {
  return accessors.push({bufferView:append(floatBuffer(values),target),componentType:5126,count:values.length/size,type,...bounds})-1;
}
function indices(values) {
  const data=Buffer.alloc(2*values.length);
  values.forEach((value,i)=>data.writeUInt16LE(value,2*i));
  return accessors.push({bufferView:append(data,34963),componentType:5123,count:values.length,type:'SCALAR'})-1;
}
function shape(arched,w,h) {
  const p=[], n=[], uv=[], tangent=[], faces=[];
  const nx=arched?32:1, ny=arched?12:1;
  for(let y=0;y<=ny;y++) for(let x=0;x<=nx;x++) {
    const u=x/nx,v=y/ny,angle=arched?(u-.5)*1.28:0;
    const s=Math.sin(angle), c=Math.cos(angle);
    p.push(arched?s*1.74:(u-.5)*w,(v-.5)*h,arched?(c-1)*1.74:0);
    n.push(s,0,c); uv.push(u,1-v); tangent.push(c,0,-s,-1);
    if(x<nx&&y<ny) {
      const i=y*(nx+1)+x, top=i+nx+1;
      faces.push(i,i+1,top+1,i,top+1,top);
    }
  }
  const bounds={min:[0,1,2].map(a=>Math.min(...p.filter((_,i)=>i%3===a))),
    max:[0,1,2].map(a=>Math.max(...p.filter((_,i)=>i%3===a)))};
  return {
    attributes:{POSITION:floats(p,'VEC3',3,34962,bounds),NORMAL:floats(n,'VEC3',3,34962),TEXCOORD_0:floats(uv,'VEC2',2,34962)},
    indices:indices(faces), tangent:floats(tangent,'VEC4',4,34962), count:p.length/3
  };
}
const panel=shape(true,2,1.8), card=shape(false,1.25,1.55);
const images=[
  png((x,y)=>[75+(Math.floor(x/16)+Math.floor(y/16))%2*100,72+y,32+x*.5,255]),
  png((x,y)=>[128+45*Math.sin(x*Math.PI/8),128+38*Math.cos(y*Math.PI/8),239,255]),
  png((x,y)=>[0,55+y,38+x,255]),
  png((x,y)=>[x%16<3||y%16<3?102:249,0,0,255]),
  png((x,y)=>[x%32<3?226:0,y%32<3?110:1,17,255]),
  png((x,y)=>[76,189,197,x%32<9||y%32<9?18:233])
].map(data=>({bufferView:append(data),mimeType:'image/png'}));
const transformName='KHR_texture_transform', emissionName='KHR_materials_emissive_strength';
function map(index,offset,scale,rotation,fields={}) {
  return {index,...fields,extensions:{[transformName]:{offset,scale,rotation}}};
}
const opaque={name:'PBR panel',pbrMetallicRoughness:{
  baseColorFactor:[.84,.87,.91,1],metallicFactor:.78,roughnessFactor:.85,
  baseColorTexture:map(0,[.13,.08],[1.8,1.53],.31),
  metallicRoughnessTexture:map(2,[.09,.15],[1.1,1.65],-.11)
},normalTexture:map(1,[.18,0],[2.4,1.8],-.21,{scale:.7}),
  occlusionTexture:map(3,[.05,-.04],[1.25,1.25],.1,{strength:.76}),
  emissiveTexture:map(4,[.08,.11],[1.5,1.7],.16),emissiveFactor:[.49,.14,.07],
  extensions:{[emissionName]:{emissiveStrength:1.8}}};
opaque.normalTexture.texCoord = 1;
opaque.normalTexture.extensions[transformName].texCoord = 0;
const mask={name:'Cutout',alphaMode:'MASK',alphaCutoff:.47,pbrMetallicRoughness:{
  baseColorTexture:map(5,[.08,.15],[1.5,1.8],.25),baseColorFactor:[1,1,1,.84],metallicFactor:0,roughnessFactor:.8}};
const blend={name:'Blend',alphaMode:'BLEND',pbrMetallicRoughness:{
  baseColorTexture:map(5,[.11,-.07],[1.2,1.5],-.2),baseColorFactor:[.53,1,.78,.53],metallicFactor:0,roughnessFactor:.78}};
function mesh(shape,material,tangents=false) {
  const attributes={...shape.attributes};
  if (tangents) attributes.TANGENT=shape.tangent;
  return {primitives:[{attributes,indices:shape.indices,material}]};
}
function glb(name,doc) {
  align();
  doc.buffers=[{byteLength:length}]; doc.bufferViews=views; doc.accessors=accessors;
  const meta=Buffer.from(JSON.stringify(doc),'utf8');
  const json=Buffer.alloc(Math.ceil(meta.length/4)*4,0x20);
  meta.copy(json);
  const head=Buffer.alloc(20), binary=Buffer.alloc(8);
  head.write('glTF'); head.writeUInt32LE(2,4); head.writeUInt32LE(28+json.length+length,8);
  head.writeUInt32LE(json.length,12); head.write('JSON',16);
  binary.writeUInt32LE(length); binary.write('BIN\0',4);
  writeFileSync(join(output,name+'.glb'),Buffer.concat([head,json,binary,...bin]),{flag:'wx'});
}
const scene={
  asset:{version:'2.0',generator:'LLMGameEngine G3 procedural fixture'},
  extensionsUsed:[transformName,emissionName],extensionsRequired:[transformName,emissionName],
  scene:0,scenes:[{nodes:[0,1,2,3]}],nodes:[
    {name:'Explicit tangents',mesh:0,translation:[-1.22,1.06,0]},
    {name:'Screen derivatives',mesh:1,translation:[1.22,1.06,0]},
    {name:'Cutout',mesh:2,translation:[-.58,.78,1.2]},
    {name:'Blend',mesh:3,translation:[.69,.88,1.65]}
  ],meshes:[mesh(panel,0,true),mesh(panel,0),mesh(card,1),mesh(card,2)],
  materials:[opaque,mask,blend],images,textures:images.map((_,source)=>({source,sampler:0})),
  samplers:[{minFilter:9987,magFilter:9729,wrapS:10497,wrapT:10497}]
};
glb('mapped',structuredClone(scene));
for(const [name,change] of [
  ['flat-tangents',model=>delete model.meshes[0].primitives[0].attributes.NORMAL],
  ['unknown-required',model=>model.extensionsRequired.push('KHR_materials_transmission')],
  ['optional-transmission',model=>model.materials[0].extensions.KHR_materials_transmission={transmissionFactor:.52}],
  ['double-sided',model=>model.materials[0].doubleSided=true],
  ['uv1',model=>model.materials[0].normalTexture.extensions[transformName].texCoord=1]
]){
  const model=structuredClone(scene);
  change(model); glb(name,model);
}
const rig=structuredClone(scene);
rig.scenes=[{nodes:[0,1]}]; rig.nodes=[{mesh:0,skin:0},{name:'Joint'}];
rig.meshes=[mesh(panel,0,true)]; rig.materials=[structuredClone(opaque)]; rig.skins=[{skeleton:1,joints:[1]}];
const joints=append(Buffer.alloc(4*panel.count),34962);
rig.meshes[0].primitives[0].attributes.JOINTS_0=accessors.push({bufferView:joints,componentType:5121,count:panel.count,type:'VEC4'})-1;
rig.meshes[0].primitives[0].attributes.WEIGHTS_0=floats(Array.from({length:4*panel.count},(_,i)=>i%4===0?1:0),'VEC4',4,34962);
const time=floats([0,1],'SCALAR',1,0,{min:[0],max:[1]});
const key=floats([0,0,0,1,0,Math.sin(.24),0,Math.cos(.24)],'VEC4',4);
rig.animations=[{name:'Turn',samplers:[{input:time,output:key,interpolation:'LINEAR'}],
  channels:[{sampler:0,target:{node:1,path:'rotation'}}]}];
glb('skinned',rig);

// An asymmetric texture and a normal with strong +Y distinguish both sign errors on the GPU.
const orientationImages=[
  png(x=>x<side/3?[0,0,255,255]:[255,0,0,255]),
  png(()=>[128,224,223,255])
].map(data=>({bufferView:append(data),mimeType:'image/png'}));
const reference=structuredClone(card);
reference.attributes.NORMAL=floats(Array.from({length:card.count},()=>[1,193,191]).flat()
  .map(value=>value/Math.hypot(1,193,191)),'VEC3',3,34962);
const plusY=structuredClone(card);
plusY.tangent=floats(Array.from({length:card.count},()=>[1,0,0,1]).flat(),'VEC4',4,34962);
const mirror=structuredClone(plusY);
mirror.attributes.TEXCOORD_0=floats([1,1,0,1,1,0,0,0],'VEC2',2,34962);
mirror.tangent=floats(Array.from({length:card.count},()=>[-1,0,0,-1]).flat(),'VEC4',4,34962);
const matte={baseColorFactor:[.7,.7,.7,1],metallicFactor:0,roughnessFactor:1};
glb('orientation',{
  asset:{version:'2.0',generator:'LLMGameEngine orientation regression'},
  extensionsUsed:[transformName],scene:0,scenes:[{nodes:[0,1,2,3,4,5]}],
  nodes:[[-1.45,.9,0],[0,.9,0],[1.45,.9,0],[-1.45,-.9,0],[0,-.9,0],[1.45,-.9,0]]
    .map((translation,mesh)=>({mesh,translation})),
  meshes:[mesh(card,0),mesh(plusY,1,true),mesh(plusY,1),
    mesh(reference,2),mesh(mirror,1,true),mesh(mirror,1)],
  materials:[
    {pbrMetallicRoughness:{baseColorFactor:[0,0,0,1],metallicFactor:0,roughnessFactor:1},
      emissiveFactor:[1,1,1],emissiveTexture:map(0,[.4,.8],[1,1],Math.PI/2)},
    {pbrMetallicRoughness:matte,normalTexture:{index:1}},
    {pbrMetallicRoughness:matte}
  ],
  images:orientationImages,textures:orientationImages.map((_,source)=>({source,sampler:0})),
  samplers:[{minFilter:9728,magFilter:9728,wrapS:33071,wrapT:33071}]
});
