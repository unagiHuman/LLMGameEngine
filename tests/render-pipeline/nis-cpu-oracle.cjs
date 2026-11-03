/*
The MIT License(MIT)

Copyright(c) 2022 NVIDIA CORPORATION & AFFILIATES. All rights reserved.

Permission is hereby granted, free of charge, to any person obtaining a copy of
this software and associated documentation files(the "Software"), to deal in
the Software without restriction, including without limitation the rights to
use, copy, modify, merge, publish, distribute, sublicense, and / or sell copies of
the Software, and to permit persons to whom the Software is furnished to do so,
subject to the following conditions :

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS
FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT.IN NO EVENT SHALL THE AUTHORS OR
COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER
IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN
CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.

*/
const fs=require('fs'),path=require('path');
const folder=process.argv[2];if(!folder)throw Error('fixture path required');
const cfg=fs.readFileSync(path.resolve(__dirname,'../../src/Engine.Rendering.Vulkan/Shaders/nis-upscale.slang'),'utf8');
function coeff(name){let m=cfg.match(new RegExp('static const float '+name+'\\[64\\]\\[8\\] = (\\{[\\s\\S]*?\\});'));if(!m)throw name;let rows=[...m[1].matchAll(/\{([^{}]+)\}/g)].map(r=>r[1].split(',').map(Number.parseFloat));if(rows.length!==64)throw Error('coeff count');return rows}
const scale=coeff('coef_scale'),usm=coeff('coef_usm');
const W=960,H=540,OW=1920,OH=1080,sat=x=>Math.min(1,Math.max(0,x)),mix=(a,b,t)=>a+(b-a)*t;
function image(file){const b=fs.readFileSync(path.join(folder,file));return new Float32Array(b.buffer,b.byteOffset,b.byteLength/4)}
function pixel(img,x,y){x=Math.min(W-1,Math.max(0,x));y=Math.min(H-1,Math.max(0,y));let i=(y*W+x)*4;return [img[i],img[i+1],img[i+2],img[i+3]]}
function sample(img,x,y){x=Math.min(W-1,Math.max(0,x));y=Math.min(H-1,Math.max(0,y));let ix=Math.floor(x),iy=Math.floor(y),fx=x-ix,fy=y-iy,a=pixel(img,ix,iy),b=pixel(img,ix+1,iy),c=pixel(img,ix,iy+1),d=pixel(img,ix+1,iy+1);return a.map((v,k)=>mix(mix(v,b[k],fx),mix(c[k],d[k],fx),fy))}
function lum(v){return .2126*v[0]+.7152*v[1]+.0722*v[2]}
function edge(p,i,j){let g0=Math.abs(p[i][j]+p[i][j+1]+p[i][j+2]-p[i+2][j]-p[i+2][j+1]-p[i+2][j+2]),g45=Math.abs(p[i+1][j]+p[i][j]+p[i][j+1]-p[i+2][j+1]-p[i+2][j+2]-p[i+1][j+2]),g90=Math.abs(p[i][j]+p[i+1][j]+p[i+2][j]-p[i][j+2]-p[i+1][j+2]-p[i+2][j+2]),g135=Math.abs(p[i+1][j]+p[i+2][j]+p[i+2][j+1]-p[i][j+1]-p[i][j+2]-p[i+1][j+2]);let a=Math.max(g0,g90),b=Math.max(g45,g135);if(a+b===0)return [0,0,0,0];let c0=a>Math.min(g0,g90)*(2*1127/1024)&&a>64/1024&&a>Math.min(g45,g135),c1=b>Math.min(g45,g135)*(2*1127/1024)&&b>64/1024&&b>Math.min(g0,g90),e=a/(a+b),f=c0&&c1?e:1,g=c0&&c1?1-e:1;return [c0&&a===g0?f:0,c0&&a!==g0?f:0,c1&&b===g45?g:0,c1&&b!==g45?g:0]}
function poly(p,phase){let y=0,u=0;for(let i=0;i<6;i++){y+=scale[phase][i]*p[i];u+=usm[phase][i]*p[i]}let ramp=1-sat((y-.45)/.45),strength=ramp*1.2+.4,limit=(ramp*.36+.14)*y;u=Math.min(limit,Math.max(-limit,u*strength));let select=phase<=32,a0=Math.min(p[1],p[2],select?p[0]:p[3]),a1=Math.max(p[1],p[2],select?p[0]:p[3]),b0=Math.min(p[3],p[4],select?p[2]:p[5]),b1=Math.max(p[3],p[4],select?p[2]:p[5]),ratio=Math.max(a1-a0,b1-b0)/(Math.min(a1-a0,b1-b0)+1/255);return y+u*(1-sat((ratio-2)/8))}
function dirs(p,fx,fy,w){let v=0;if(w[0]>0)v+=poly(Array.from({length:6},(_,i)=>mix(p[i][2],p[i][3],fx)),Math.floor(fy*64))*w[0];if(w[1]>0)v+=poly(Array.from({length:6},(_,i)=>mix(p[2][i],p[3][i],fy)),Math.floor(fx*64))*w[1];
if(w[2]>0){let t=.5+.5*(fx-fy),v7=[];v7[1]=mix(p[2][1],p[1][2],t);v7[3]=mix(p[3][2],p[2][3],t);v7[5]=mix(p[4][3],p[3][4],t);t-=.5;let a=t>=0?p[0][2]:p[2][0],b=t>=0?p[1][3]:p[3][1],c=t>=0?p[2][4]:p[4][2],d=t>=0?p[3][5]:p[5][3];v7[0]=mix(p[1][1],a,Math.abs(t));v7[2]=mix(p[2][2],b,Math.abs(t));v7[4]=mix(p[3][3],c,Math.abs(t));v7[6]=mix(p[4][4],d,Math.abs(t));let z=fx+fy,shift=z>=1?1:0;v+=poly(v7.slice(shift,shift+6),Math.floor((z-shift)*64))*w[2]}
if(w[3]>0){let t=.5*(fx+fy),v7=[];v7[1]=mix(p[3][1],p[4][2],t);v7[3]=mix(p[2][2],p[3][3],t);v7[5]=mix(p[1][3],p[2][4],t);t-=.5;let a=t>=0?p[5][2]:p[3][0],b=t>=0?p[4][3]:p[2][1],c=t>=0?p[3][4]:p[1][2],d=t>=0?p[2][5]:p[0][3];v7[0]=mix(p[4][1],a,Math.abs(t));v7[2]=mix(p[3][2],b,Math.abs(t));v7[4]=mix(p[2][3],c,Math.abs(t));v7[6]=mix(p[1][4],d,Math.abs(t));let z=1+fx-fy,shift=z>=1?1:0;v+=poly(v7.slice(shift,shift+6),Math.floor((z-shift)*64))*w[3]}return v}
function nis(img,x,y){let sx=(x+.5)*W/OW-.5,sy=(y+.5)*H/OH-.5,ix=Math.floor(sx),iy=Math.floor(sy),fx=sx-ix,fy=sy-iy;let bx=Math.floor(x/32)*32,by=Math.floor(y/24)*24,startX=Math.floor((bx+.5)*W/OW-.5),startY=Math.floor((by+.5)*H/OH-.5),px=ix-startX,py=iy-startY;let p=Array.from({length:6},(_,i)=>Array.from({length:6},(_,j)=>{let tx=(startX+2*Math.floor((px+j)/2))<0?1e12:ix+j-2,ty=(startY+2*Math.floor((py+i)/2))<0?1e12:iy+i-2;return lum(sample(img,tx,ty))}));let p4=Array.from({length:4},(_,i)=>p[i+1].slice(1,5));let e00=edge(p4,0,0),e01=edge(p4,0,1),e10=edge(p4,1,0),e11=edge(p4,1,1),w=e00.map((v,k)=>mix(mix(v,e01[k],fx),mix(e10[k],e11[k],fx),fy));let normal=0;for(let j=0;j<6;j++){let col=0;for(let i=0;i<6;i++)col+=p[i][j]*scale[Math.floor(fy*64)][i];normal+=col*scale[Math.floor(fx*64)][j]}let out=normal*(1-w.reduce((a,b)=>a+b,0))+dirs(p,fx,fy,w);let aa=pixel(img,ix,iy),ab=pixel(img,ix+1,iy),ba=pixel(img,ix,iy+1),bb=pixel(img,ix+1,iy+1),rgb=aa.map((v,k)=>mix(mix(v,ab[k],fx),mix(ba[k],bb[k],fx),fy)),correction=out-lum(rgb);return rgb.slice(0,3).map(c=>c+correction)}
const points=[[0,0],[11,9],[400,500],[960,540],[1919,1079],[700,400],[1100,500],[800,300],[1000,600],[1350,700],[520,700],[1250,850],[1719,378],[303,913]];
for(let y=0;y<8;y++)for(let x=0;x<8;x++)points.push([700+x,400+y]);
let inp=image('nis-tone.f32'),out=image('nis-scaled.f32');let rows=points.map(([x,y])=>{let expected=nis(inp,x,y),actual=[0,1,2].map(c=>out[(y*OW+x)*4+c]);return {x,y,expected,actual,maxError:Math.max(...expected.map((v,k)=>Math.abs(v-actual[k])))}});let maxError=Math.max(...rows.map(r=>r.maxError));fs.writeFileSync(path.join(folder,'nis-cpu-oracle.json'),JSON.stringify({source:'NVIDIAImageScaling v1.0.3 CPU equation, SDR sharpness 0.5',maxError,tolerance:.0002,passed:maxError<.0002,rows},null,2));console.log(JSON.stringify({maxError,tolerance:.0002,passed:maxError<.0002}));if(maxError>=.0002)process.exitCode=1;
