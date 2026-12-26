import {g, R, G, clear, px, check, fs, program} from '../common.js';
// Vertices in window coordinates (0.5,0.5), (3.5,0.5), (3.5,3.5).
program(fs,'void main(){gl_Position=vec4(gl_VertexID==0?-.75:.75,gl_VertexID==2?.75:-.75,0.,1.);}');
clear(R);g.drawArrays(g.LINE_LOOP,0,3);
check('closing edge',px(1,1),G);
