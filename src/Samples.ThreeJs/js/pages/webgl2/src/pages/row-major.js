import {g, R, G, clear, px, check, program, draw} from '../common.js';
const p=program('layout(std140,row_major) uniform T { mat3x2 m; }; out vec4 o; void main(){float v=m[1][1];o=vec4(1.-v,v,0,1);}');
const block=g.getUniformBlockIndex(p,'T');
check('T bytes',g.getActiveUniformBlockParameter(p,block,g.UNIFORM_BLOCK_DATA_SIZE),32);
g.uniformBlockBinding(p,block,0);
const b=g.createBuffer();g.bindBuffer(g.UNIFORM_BUFFER,b);
g.bufferData(g.UNIFORM_BUFFER,new Float32Array([0,0,0,0, 0,1,0,0]),g.STATIC_DRAW);
g.bindBufferBase(g.UNIFORM_BUFFER,0,b);
clear(R);draw();check('row 1 col 1',px(),G);
