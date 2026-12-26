import {g, R, G, B, clear, px, check, program, draw} from '../common.js';
// Run at least 36 frames. The same texture B is respecified after a steady pattern.
// Inspect vkBindImageMemory with validation. Size and alignment depend on the GPU.
if(!g.getExtension('EXT_color_buffer_float'))throw Error('float color target required');
const F=g.FRAMEBUFFER,T=g.TEXTURE_2D,C=g.COLOR_ATTACHMENT0;
function define(b,w,half=false){
  g.bindTexture(T,b.t);
  g.texImage2D(T,0,half?g.RGBA16F:g.RGBA8,w,256,0,g.RGBA,half?g.HALF_FLOAT:g.UNSIGNED_BYTE,null);
  g.texParameteri(T,g.TEXTURE_MIN_FILTER,g.NEAREST);g.texParameteri(T,g.TEXTURE_MAG_FILTER,g.NEAREST);
  g.bindFramebuffer(F,b.f);g.framebufferTexture2D(F,C,T,b.t,0);give(b);return b;
}
const give=b=>{g.bindFramebuffer(F,b.f);g.invalidateFramebuffer(F,[C]);};
const make=w=>define({f:g.createFramebuffer(),t:g.createTexture()},w);
const a=make(384),b=make(256),z=make(512);
const sample=program('uniform highp sampler2D t;out vec4 o;void main(){o=texelFetch(t,ivec2(0),0);}');
let k=0;
function frame(){
  if(k===34)define(b,128,true);
  g.bindFramebuffer(F,a.f);clear(R);g.bindFramebuffer(F,b.f);clear(G);
  if(k===34){
    g.bindFramebuffer(F,null);g.bindTexture(T,b.t);g.useProgram(sample);
    draw();check('B after redefinition',px(),G);
  }
  give(a);give(b);g.bindFramebuffer(F,z.f);clear(B);give(z);
  g.bindFramebuffer(F,null);if(++k<=34)requestAnimationFrame(frame);
}
requestAnimationFrame(frame);
