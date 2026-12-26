import {g, G, px, check, program, draw} from '../common.js';
const p=program('uniform float average;out vec4 o;void main(){o=vec4(1.-average,average,0,1);}');
const loc=g.getUniformLocation(p,'average');
check('active uniform',g.getActiveUniform(p,0).name,'average');
check('can set average',loc!==null,true);g.uniform1f(loc,1);
draw();check('original name',px(),G);
program('out vec4 o;\n#if __VERSION__ == 300\nvoid main(){o=vec4(0,1,0,1);}\n#else\nvoid main(){o=vec4(1,0,0,1);}\n#endif');
draw();check('ES version 300',px(),G);
