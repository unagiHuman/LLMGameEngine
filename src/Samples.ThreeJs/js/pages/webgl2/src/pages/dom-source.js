import {g, R, G, B, px, check, target} from '../common.js';
const W=[255,255,255,255], data=new ImageData(new Uint8ClampedArray([...R,...G,...B,...W]),2,2);
const canvas=document.createElement('canvas'); canvas.width=canvas.height=2;
canvas.getContext('2d').putImageData(data,0,0);
const image=new Image(); image.src='data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAIAAAACCAYAAABytg0kAAAAE0lEQVR4nGP4z8DwHwwZGP6DAQBJyAn3FGMynQAAAABJRU5ErkJggg=='; await image.decode();
const video=document.createElement('video'); // a decoded frame, independent of host codecs
Object.defineProperties(video,{_shown:{value:0},videoWidth:{value:2},videoHeight:{value:2},__pixels:{value:()=>data.data}});
for(const [name,src] of Object.entries({canvas,image,data,video})){
  target(2,2);
  g.texSubImage2D(g.TEXTURE_2D,0,0,0,2,2,g.RGBA,g.UNSIGNED_BYTE,src);
  check(name+' corners',[px(),px(1,0),px(0,1),px(1,1)],[R,G,B,W]);
  g.pixelStorei(g.UNPACK_SKIP_PIXELS,1);g.pixelStorei(g.UNPACK_SKIP_ROWS,1);
  g.texSubImage2D(g.TEXTURE_2D,0,0,0,1,1,g.RGBA,g.UNSIGNED_BYTE,src);
  check(name+' crop',px(),W);
  g.pixelStorei(g.UNPACK_SKIP_PIXELS,0);g.pixelStorei(g.UNPACK_SKIP_ROWS,0);
  const t=g.createTexture();g.bindTexture(g.TEXTURE_2D,t);g.pixelStorei(g.UNPACK_FLIP_Y_WEBGL,true);
  g.texImage2D(g.TEXTURE_2D,0,g.RGBA,2,2,0,g.RGBA,g.UNSIGNED_BYTE,src);
  g.framebufferTexture2D(g.FRAMEBUFFER,g.COLOR_ATTACHMENT0,g.TEXTURE_2D,t,0);
  check(name+' flip',px(),B);g.pixelStorei(g.UNPACK_FLIP_Y_WEBGL,false);
}
let refused=false;
try {g.texSubImage2D(g.TEXTURE_2D,0,0,0,1,1,g.RGBA,g.UNSIGNED_BYTE,{});} catch {refused=true;}
check('unsupported',refused,true);
