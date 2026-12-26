import {g, G, clear, px, check, target, draw} from '../common.js';
const vs='void main(){gl_Position=vec4(gl_VertexID==1?3.:-1.,gl_VertexID==2?3.:-1.,0.,1.);}';
const fs='layout(location=0) out vec4 o;void main(){o=vec4(0,1,0,1);}';
const pre='#version 300 es\nprecision highp float;\n';
function program(f=fs,v=vs){
  const p=g.createProgram();
  for(const [kind,src] of [[g.VERTEX_SHADER,v],[g.FRAGMENT_SHADER,f]]){
    const s=g.createShader(kind);g.shaderSource(s,pre+src);g.compileShader(s);g.attachShader(p,s);
  }
  g.linkProgram(p);
  if(!g.getProgramParameter(p,g.LINK_STATUS))throw Error(g.getProgramInfoLog(p));
  g.useProgram(p);return p;
}
// The object is fixed. Camera translation in clip space is the only change.
const ext=g.getExtension('ENGINE_motion');
if(!ext){console.log('ENGINE_motion unavailable: reference only, not a motion measurement');clear(G);}
else {
  g.getExtension('EXT_color_buffer_float');
  const {f}=target();
  const m=g.createTexture();g.bindTexture(g.TEXTURE_2D,m);
  g.texStorage2D(g.TEXTURE_2D,1,g.RG16F,4,4);
  g.texParameteri(g.TEXTURE_2D,g.TEXTURE_MIN_FILTER,g.NEAREST);
  g.texParameteri(g.TEXTURE_2D,g.TEXTURE_MAG_FILTER,g.NEAREST);
  const p=program(fs,'uniform mat4 viewMatrix;void main(){gl_Position=viewMatrix*vec4(gl_VertexID==1?3.:-1.,gl_VertexID==2?3.:-1.,0.,1.);}');
  const loc=g.getUniformLocation(p,'viewMatrix');
  const test=program('uniform highp sampler2D u;uniform float want;out vec4 o;void main(){float m=texelFetch(u,ivec2(1),0).x;o=abs(m-want)<0.001?vec4(0,1,0,1):vec4(1,0,0,1);}');
  function step(x,still,want){
    g.bindFramebuffer(g.FRAMEBUFFER,f);ext.frame(f,m);ext.object(1);ext.still(still);
    g.useProgram(p);g.uniformMatrix4fv(loc,false,new Float32Array([1,0,0,0,0,1,0,0,0,0,1,0,x,0,0,1]));
    draw();ext.still(false);ext.frame(f,null);
    g.bindFramebuffer(g.FRAMEBUFFER,null);g.useProgram(test);
    g.uniform1f(g.getUniformLocation(test,'want'),want);draw();
    check('still='+still+' expected dx='+want,px(1,1),G);
  }
  step(0,false,0);step(.5,false,-.25);step(0,true,.25);
}
