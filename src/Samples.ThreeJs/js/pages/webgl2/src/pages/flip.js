const c=document.getElementById('c');
c.width=innerWidth;c.height=innerHeight;
const g=c.getContext('webgl2',{antialias:false,alpha:true,preserveDrawingBuffer:true});
if(!g) throw Error("WebGL2 required");
g.viewport(0,0,c.width,c.height);
const R=[255,0,0,255],G=[0,255,0,255],B=[0,0,255,255],K=[0,0,0,255],Z=[0,0,0,0];
const clear=(v)=>{g.clearColor(...v.map(x=>x/255));g.clear(g.COLOR_BUFFER_BIT);};
const px=(x=0,y=0)=>{const a=new Uint8Array(4);g.readPixels(x,y,1,1,g.RGBA,g.UNSIGNED_BYTE,a);return [...a];};
function check(label,value,want){
  const ok=JSON.stringify(value)===JSON.stringify(want);
  console.log('flip '+label+' '+(ok?'OK':'DIFF')+' expected '+JSON.stringify(want)+' got '+JSON.stringify(value));
  if(!ok) document.title='DIFF flip';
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
// Match the engine output size for direct rendering. Sample the bottom and top rows.
const body='out vec4 o;void main(){o=gl_FragCoord.y<1.0?vec4(0,1,0,1):vec4(1,0,0,1);}';
for(const head of ['', '#ifdef MY_EXTENSION\n#extension GL_EXT_shader_texture_lod : require\n#endif\n']){
  program(head+body);draw();check(head?'inactive directive':'control',[px(),px(0,c.height-1)],[G,R]);
}
