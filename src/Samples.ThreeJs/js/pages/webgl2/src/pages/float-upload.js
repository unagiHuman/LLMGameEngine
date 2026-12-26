import {g, G, px, check, program, draw} from '../common.js';
const t=g.createTexture();g.bindTexture(g.TEXTURE_2D,t);
g.texParameteri(g.TEXTURE_2D,g.TEXTURE_MIN_FILTER,g.NEAREST);
g.texParameteri(g.TEXTURE_2D,g.TEXTURE_MAG_FILTER,g.NEAREST);
g.texStorage2D(g.TEXTURE_2D,1,g.R16F,1,1);
g.texSubImage2D(g.TEXTURE_2D,0,0,0,1,1,g.RED,g.FLOAT,new Float32Array([1]));
program('uniform highp sampler2D u;out vec4 o;void main(){float v=texelFetch(u,ivec2(0),0).r;o=vec4(1.-v,v,0,1);}');
draw();check('R16F from FLOAT 1.0',px(),G);
