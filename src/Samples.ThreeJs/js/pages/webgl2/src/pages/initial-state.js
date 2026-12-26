const c=document.getElementById('c');
const g=c.getContext('webgl2',{antialias:false,alpha:true,preserveDrawingBuffer:true});
if(!g) throw Error("WebGL2 required");
const R=[255,0,0,255],G=[0,255,0,255],B=[0,0,255,255],K=[0,0,0,255],Z=[0,0,0,0];
const clear=(v)=>{g.clearColor(...v.map(x=>x/255));g.clear(g.COLOR_BUFFER_BIT);};
const px=(x=0,y=0)=>{const a=new Uint8Array(4);g.readPixels(x,y,1,1,g.RGBA,g.UNSIGNED_BYTE,a);return [...a];};
function check(label,value,want){
  const ok=JSON.stringify(value)===JSON.stringify(want);
  console.log('initial-state '+label+' '+(ok?'OK':'DIFF')+' expected '+JSON.stringify(want)+' got '+JSON.stringify(value));
  if(!ok) document.title='DIFF initial-state';
}
const vs='void main(){gl_Position=vec4(gl_VertexID==1?3.:-1.,gl_VertexID==2?3.:-1.,0.,1.);}';
const fs='out vec4 o;void main(){o=vec4(0,1,0,1);}';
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
const draw=()=>g.drawArrays(g.TRIANGLES,0,3);
check('VIEWPORT',Array.from(g.getParameter(g.VIEWPORT)),[0,0,4,4]);
check('SCISSOR_BOX',Array.from(g.getParameter(g.SCISSOR_BOX)),[0,0,4,4]);
check('PACK_ALIGNMENT',g.getParameter(g.PACK_ALIGNMENT),4);
clear(R);program('out vec4 o; void main(){o=vec4(0,1,0,1);}',
  'void main(){gl_Position=vec4(gl_VertexID==1?1.:-1.,gl_VertexID==2?1.:-1.,0.,1.);}');
draw();check('lower-left and upper-right',[px(0,0),px(3,3)],[G,R]);
g.bindFramebuffer(g.FRAMEBUFFER,g.createFramebuffer());
check('empty framebuffer',g.checkFramebufferStatus(g.FRAMEBUFFER),g.FRAMEBUFFER_INCOMPLETE_MISSING_ATTACHMENT);
g.bindFramebuffer(g.FRAMEBUFFER,null);
