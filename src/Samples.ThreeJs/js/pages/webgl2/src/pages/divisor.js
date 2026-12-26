import {g, R, G, K, clear, px, check, program} from '../common.js';
// Four source records are allocated even if a backend fetches one per instance.
const v='layout(location=0) in float flag; flat out highp int i; flat out float a; void main(){a=flag;i=gl_InstanceID;vec2 q=vec2(gl_VertexID==1?3.:-1.,gl_VertexID==2?3.:-1.); gl_Position=vec4(q,0.,1.);}';
const f='flat in highp int i; flat in float a;out vec4 o;void main(){if(int(gl_FragCoord.x)!=i) discard;o=vec4(1.-a,a,0.,1.);}';
program(f,v);
g.bindBuffer(g.ARRAY_BUFFER,g.createBuffer());
g.bufferData(g.ARRAY_BUFFER,new Float32Array([1,0,0,0]),g.STATIC_DRAW);
g.vertexAttribPointer(0,1,g.FLOAT,false,0,0);g.enableVertexAttribArray(0);
g.vertexAttribDivisor(0,2);clear(K);
g.drawArraysInstanced(g.TRIANGLES,0,3,4);
check('per two instances',[0,1,2,3].map(x=>px(x)),[G,G,R,R]);
