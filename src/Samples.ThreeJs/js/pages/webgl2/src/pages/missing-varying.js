import {g, R, G, clear, px, check, vs, pre, program, draw} from '../common.js';
// No use or draw of a program that must not link.
const p=g.createProgram();
for(const [type,src] of [[g.VERTEX_SHADER,vs],[g.FRAGMENT_SHADER,'in vec3 absent;out vec4 o;void main(){o=vec4(absent,1.);}']]){
 const s=g.createShader(type);g.shaderSource(s,pre+src);g.compileShader(s);g.attachShader(p,s);
}
g.linkProgram(p);const linked=g.getProgramParameter(p,g.LINK_STATUS);
check('link',linked,false);clear(linked?R:G);check('link refusal',px(),G);
