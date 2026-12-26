import {g, G, clear, px, check} from '../common.js';
const t=g.createTexture();g.bindTexture(g.TEXTURE_2D,t);
g.texStorage2D(g.TEXTURE_2D,1,g.RGBA8,1,1);
clear(G);g.copyTexSubImage2D(g.TEXTURE_2D,0,0,0,0,0,1,1);
g.bindFramebuffer(g.FRAMEBUFFER,g.createFramebuffer());
g.framebufferTexture2D(g.FRAMEBUFFER,g.COLOR_ATTACHMENT0,g.TEXTURE_2D,t,0);
check('copied texel',px(),G);
