import {g, R, G, B, clear, px, check} from '../common.js';
// Safe fixed-size block with a valid 32-byte binding. This is the positive control.
// The undersized case is checked only by CPU reflection in cpu-shader.ps1.
const e=g.getExtension('ENGINE_compute');
if(!e){console.log('ENGINE_compute unavailable: reference only');clear(G);}
else {
  const s=g.createShader(e.COMPUTE_SHADER);
  g.shaderSource(s,'#version 310 es\nlayout(local_size_x=1) in;layout(std430,binding=0) buffer B {vec4 v[2];};void main(){v[1]=vec4(1);}');
  g.compileShader(s);const p=g.createProgram();g.attachShader(p,s);g.linkProgram(p);
  if(!g.getProgramParameter(p,g.LINK_STATUS))throw Error(g.getProgramInfoLog(p));g.useProgram(p);
  const b=g.createBuffer(),a=new Float32Array(8);
  g.bindBuffer(e.SHADER_STORAGE_BUFFER,b);g.bufferData(e.SHADER_STORAGE_BUFFER,a,g.DYNAMIC_COPY);
  g.bindBufferBase(e.SHADER_STORAGE_BUFFER,0,b);e.dispatchCompute(1,1,1);
  g.getBufferSubData(e.SHADER_STORAGE_BUFFER,0,a);
  check('two vec4s',[...a],[0,0,0,0,1,1,1,1]);
  clear(a[4]===1?G:R);check('second vector',px(),G);
}
