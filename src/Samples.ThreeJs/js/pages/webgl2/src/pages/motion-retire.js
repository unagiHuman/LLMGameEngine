import {g, G, clear, px, check, target, program, draw} from '../common.js';
// Repeat a development reload and inspect the recorder allocation ledger after each old slot completes.
// The buffer is intentionally left live at context destruction.
const m=g.getExtension('ENGINE_motion');
if(!m){console.log('motion not available, no allocation test');clear(G);}
else {
  g.getExtension('EXT_color_buffer_float');
  const {f}=target(),v=g.createTexture();g.bindTexture(g.TEXTURE_2D,v);
  g.texStorage2D(g.TEXTURE_2D,1,g.RG16F,4,4);
  const a=new Float32Array(262148);a.set([-1,-1,3,-1,-1,3]);
  g.bindBuffer(g.ARRAY_BUFFER,g.createBuffer());g.bufferData(g.ARRAY_BUFFER,a,g.DYNAMIC_DRAW);
  g.vertexAttribPointer(0,2,g.FLOAT,false,0,0);g.enableVertexAttribArray(0);
  program('layout(location=0) out vec4 o;void main(){o=vec4(0,1,0,1);}',
    'layout(location=0) in vec2 xy;void main(){gl_Position=vec4(xy,0,1);}');
  m.frame(f,v);draw();m.frame(f,null);
  g.bufferSubData(g.ARRAY_BUFFER,0,new Float32Array([-.9,-1]));
  check('color before retirement',px(),G);
  g.bindFramebuffer(g.FRAMEBUFFER,null);clear(G);
}
