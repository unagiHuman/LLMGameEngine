import fs from 'node:fs';
import path from 'node:path';

const target=path.resolve(process.argv[2]);
fs.mkdirSync(target);
const corners=[[-.75,-.85,0],[.75,-.85,0],[.75,.85,0],[-.75,.85,0]];
function glb(kind, rgba, {skin=false, color=true, mask=false}={}){
    const bytes=[], bufferViews=[], accessors=[];
    let length=0;
    function add(data,type,count,componentType,other={}){
        const pad=(4-length%4)%4;
        if(pad){bytes.push(Buffer.alloc(pad));length+=pad;}
        const view=bufferViews.push({buffer:0,byteOffset:length,byteLength:data.length})-1;
        bytes.push(data);length+=data.length;
        return accessors.push({bufferView:view,componentType,count,type,...other})-1;
    }
    function floats(data,type,count,extra){
        const storage=Buffer.alloc(data.length*4);
        data.forEach((n,i)=>storage.writeFloatLE(n,i*4));
        return add(storage,type,count,5126,extra);
    }
    const attributes={
        POSITION:floats(corners.flat(),'VEC3',4,{min:[-.75,-.85,0],max:[.75,.85,0]}),
        NORMAL:floats([0,0,1,0,0,1,0,0,1,0,0,1],'VEC3',4)
    };
    if(color)attributes.COLOR_0=add(Buffer.from(rgba.flat()),'VEC4',4,5121,{normalized:true});
    const index=add(Buffer.from([0,1,2,0,2,3]),'SCALAR',6,5121);
    const nodes=[{mesh:0}], scene={nodes:[0]};
    const material={pbrMetallicRoughness:{baseColorFactor:[1,1,1,1],metallicFactor:0,roughnessFactor:.8}};
    if(mask){material.alphaMode='MASK';material.alphaCutoff=.45;}
    const model={asset:{version:'2.0',generator:'G4 vertex stream probe'},scene:0,scenes:[scene],nodes,
        meshes:[{primitives:[{attributes,indices:index,material:0}]}],materials:[material],bufferViews,accessors};
    if(skin){
        attributes.JOINTS_0=add(Buffer.alloc(16),'VEC4',4,5121);
        attributes.WEIGHTS_0=floats([1,0,0,0,1,0,0,0,1,0,0,0,1,0,0,0],'VEC4',4);
        nodes[0].skin=0;
        nodes.push({name:'Joint'});
        scene.nodes.push(1);
        model.skins=[{skeleton:1,joints:[1]}];
        const time=floats([0,1],'SCALAR',2,{min:[0],max:[1]});
        const keys=floats([0,0,0,0,.5,0],'VEC3',2);
        model.animations=[{samplers:[{input:time,output:keys}],channels:[{sampler:0,target:{node:1,path:'translation'}}]}];
    }
    const pad=(4-length%4)%4;
    if(pad){bytes.push(Buffer.alloc(pad));length+=pad;}
    model.buffers=[{byteLength:length}];
    const json=Buffer.from(JSON.stringify(model),'utf8');
    const padded=Buffer.concat([json,Buffer.alloc((4-json.length%4)%4,32)]);
    const out=Buffer.alloc(28+padded.length+length);
    out.writeUInt32LE(0x46546c67,0);out.writeUInt32LE(2,4);out.writeUInt32LE(out.length,8);
    out.writeUInt32LE(padded.length,12);out.writeUInt32LE(0x4e4f534a,16);padded.copy(out,20);
    out.writeUInt32LE(length,20+padded.length);out.writeUInt32LE(0x004e4942,24+padded.length);
    Buffer.concat(bytes).copy(out,28+padded.length);
    fs.writeFileSync(path.join(target,kind+'.glb'),out,{flag:'wx'});
}
const colors=[[250,40,60,240],[45,200,80,255],[70,85,240,245],[220,190,45,0]];
const white=Array.from({length:4},()=>[255,255,255,255]);
glb('colors',colors);
glb('cutout',colors,{mask:true});
glb('skin',colors,{skin:true});
glb('white',white);
glb('plain',white,{color:false});
