import {g, R, G, K, clear, px, check, vs, fs, pre, draw} from '../common.js';
const p=g.createProgram(),v=g.createShader(g.VERTEX_SHADER),f=g.createShader(g.FRAGMENT_SHADER);
g.attachShader(p,v);g.attachShader(p,f);g.shaderSource(v,pre+vs);g.compileShader(v);
function paint(source){
  g.shaderSource(f,pre+source);g.compileShader(f);g.linkProgram(p);
  if(!g.getProgramParameter(p,g.LINK_STATUS)) throw Error(g.getProgramInfoLog(p));
  g.useProgram(p);clear(K);draw();return px(1,1); // force two separate submissions
}
check('first red',paint('out vec4 o;void main(){o=vec4(1,0,0,1);}'),R);
check('relinked green',paint(fs),G);
