import {g, R, G, clear, px, check, program, draw} from '../common.js';
const t=g.createTexture();g.bindTexture(g.TEXTURE_3D,t);
g.texStorage3D(g.TEXTURE_3D,3,g.RGBA8,2,2,4);
const a=new Uint8Array(64);for(let k=0;k<a.length;k+=4)a.set(G,k);
g.texSubImage3D(g.TEXTURE_3D,0,0,0,0,2,2,4,g.RGBA,g.UNSIGNED_BYTE,a);
g.generateMipmap(g.TEXTURE_3D);
program('uniform highp sampler3D u;out vec4 o;void main(){o=texelFetch(u,ivec3(0,0,1),1);}');
clear(R);draw();check('level 1 slice 1',px(),G);
