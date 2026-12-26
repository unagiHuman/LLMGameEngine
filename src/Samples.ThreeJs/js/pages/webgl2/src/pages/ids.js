import {g, G, K, clear, px, check, program, draw} from '../common.js';
// Only the JS object counter advances in the snapshot. No draws or shader compiles in the loop.
for(let i=0;i<32767;i++)g.deleteShader(g.createShader(g.VERTEX_SHADER));
const p=program('uniform float v;out vec4 o;void main(){o=vec4(1.-v,v,0,1);}');
const loc=g.getUniformLocation(p,'v');
console.log('id and uniform handle if exposed '+p.id+' '+loc?.id);
g.uniform1f(loc,1);clear(K);draw();check('program 32768',px(),G);
