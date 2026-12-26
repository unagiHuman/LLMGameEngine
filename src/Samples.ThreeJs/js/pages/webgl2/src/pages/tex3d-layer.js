import {g, R, G, clear, px, check, program, draw} from '../common.js';
// Valid in WebGL2. Use Vulkan validation for the native run.
const t=g.createTexture();g.bindTexture(g.TEXTURE_3D,t);
g.texStorage3D(g.TEXTURE_3D,1,g.RGBA8,4,4,2);
const fb=g.createFramebuffer();g.bindFramebuffer(g.FRAMEBUFFER,fb);
g.framebufferTextureLayer(g.FRAMEBUFFER,g.COLOR_ATTACHMENT0,t,0,1);
clear(G);g.bindFramebuffer(g.FRAMEBUFFER,null);
program('uniform highp sampler3D u;out vec4 o;void main(){o=texelFetch(u,ivec3(0,0,1),0);}');
clear(R);draw();check('slice 1',px(),G);
