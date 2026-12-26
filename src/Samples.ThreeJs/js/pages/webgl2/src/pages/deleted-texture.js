import {g, R, G, K, clear, px, check, program, draw} from '../common.js';
const t=g.createTexture();g.bindTexture(g.TEXTURE_2D,t);
g.texStorage2D(g.TEXTURE_2D,1,g.RGBA8,1,1);
g.texSubImage2D(g.TEXTURE_2D,0,0,0,1,1,g.RGBA,g.UNSIGNED_BYTE,new Uint8Array(G));
program('uniform sampler2D u;out vec4 o;void main(){o=texture(u,vec2(.5));}');
draw();check('before',px(),G);
g.deleteTexture(t);clear(R);
draw();check('unit now unbound',px(),K);
