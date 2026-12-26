import {g, G, clear, px, check, program, draw} from '../common.js';
// First use of a 128x128 black image. Validate synchronization on the Windows path.
// The center-color check cannot by itself establish ordering between clears.
const ext=g.getExtension('ENGINE_upscale');
if(!ext){console.log('ENGINE_upscale unavailable: reference only, no FSR dispatch');clear(G);}
else {
  g.getExtension('EXT_color_buffer_float');ext.link();
  const image=fmt=>{
    const t=g.createTexture();g.bindTexture(g.TEXTURE_2D,t);
    g.texStorage2D(g.TEXTURE_2D,1,fmt,128,128);
    g.texParameteri(g.TEXTURE_2D,g.TEXTURE_MIN_FILTER,g.NEAREST);
    g.texParameteri(g.TEXTURE_2D,g.TEXTURE_MAG_FILTER,g.NEAREST);
    return t;
  };
  const a=image(g.RGBA16F),d=image(g.DEPTH_COMPONENT24),m=image(g.RG16F),b=image(g.RGBA16F);
  ext.run(a,d,m,b,[0,0,0.1,100,1,16,0],true,[1,0,0,0,0,1,0,0,0,0,1,0,0,0,0,1]);
  program('uniform highp sampler2D u;out vec4 o;void main(){vec3 rgb=texelFetch(u,ivec2(64),0).rgb;o=all(lessThan(abs(rgb),vec3(.001)))?vec4(0,1,0,1):vec4(1,0,0,1);}');
  draw();check('finite black center',px(),G);
}
