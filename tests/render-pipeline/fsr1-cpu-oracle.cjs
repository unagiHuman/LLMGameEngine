/*
FidelityFX Super Resolution Sample

Copyright (c) 2021 Advanced Micro Devices, Inc. All rights reserved.
Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files(the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and / or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions :
The above copyright notice and this permission notice shall be included in
all copies or substantial portions of the Software.
THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT.IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN
THE SOFTWARE.

MIT LICENSE
===========
Copyright (c) 2014 Michal Drobot (for concepts used in "FLOAT APPROXIMATIONS").
-----------
Permission is hereby granted, free of charge, to any person obtaining a copy of this software and associated documentation
files (the "Software"), to deal in the Software without restriction, including without limitation the rights to use, copy,
modify, merge, publish, distribute, sublicense, and/or sell copies of the Software, and to permit persons to whom the
Software is furnished to do so, subject to the following conditions:
-----------
The above copyright notice and this permission notice shall be included in all copies or substantial portions of the
Software.
-----------
THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE
WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT.  IN NO EVENT SHALL THE AUTHORS OR
COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE,
ARISING FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.

*/
const fs=require('fs'),path=require('path'),dir=process.argv[2];if(!dir)throw Error('fixture path required');
const small=process.argv[3]==='--small',W=small?16:960,H=small?16:540,OW=small?32:1920,OH=small?32:1080,RW=small?16:OW,RH=small?16:OH;function image(f){let b=fs.readFileSync(path.join(dir,f));return new Float32Array(b.buffer,b.byteOffset,b.byteLength/4)}
const input=image(small?'fsr-tiny-easu-tone.f32':'fsr1-tone.f32'),easu=image(small?'fsr-tiny-rcas-tone.f32':'fsr1-easu.f32'),easuOutput=image(small?'fsr-tiny-easu-scaled.f32':'fsr1-easu.f32'),final=image(small?'fsr-tiny-rcas-scaled.f32':'fsr1-scaled.f32');
function pixel(img,w,h,x,y){x=Math.min(w-1,Math.max(0,x));y=Math.min(h-1,Math.max(0,y));let i=(y*w+x)*4;return [img[i],img[i+1],img[i+2]]}
const v=new DataView(new ArrayBuffer(4)),bits=x=>{v.setFloat32(0,x,true);return v.getUint32(0,true)},flt=x=>{v.setUint32(0,x>>>0,true);return v.getFloat32(0,true)},loRcp=x=>flt((0x7ef07ebb-bits(x))>>>0),loRsq=x=>flt((0x5f347d74-(bits(x)>>>1))>>>0),medRcp=x=>{let b=flt((0x7ef19fff-bits(x))>>>0);return b*(-b*x+2)},sat=x=>Math.min(1,Math.max(0,x)),lum=c=>c[2]*.5+(c[0]*.5+c[1]);
function easuAt(x,y){let qx=(x+.5)*W/OW-.5,qy=(y+.5)*H/OH-.5,ix=Math.floor(qx),iy=Math.floor(qy),fx=qx-ix,fy=qy-iy;
let coords=[[0,-1],[1,-1],[-1,0],[0,0],[1,0],[2,0],[-1,1],[0,1],[1,1],[2,1],[0,2],[1,2]];let c=coords.map(([x,y])=>pixel(input,W,H,ix+x,iy+y)),l=c.map(lum);let d=[0,0],len=0;
function set(w,a,b,cc,dd,e){let dx=l[dd]-l[b],dy=l[e]-l[a],lx=loRcp(Math.max(Math.abs(l[dd]-l[cc]),Math.abs(l[cc]-l[b]))),ly=loRcp(Math.max(Math.abs(l[e]-l[cc]),Math.abs(l[cc]-l[a])));d[0]+=dx*w;d[1]+=dy*w;len+=(sat(Math.abs(dx)*lx)**2+sat(Math.abs(dy)*ly)**2)*w}
set((1-fx)*(1-fy),0,2,3,4,7);set(fx*(1-fy),1,3,4,5,8);set((1-fx)*fy,3,6,7,8,10);set(fx*fy,4,7,8,9,11);
let r=d[0]*d[0]+d[1]*d[1],zero=r<1/32768,dr=zero?1:loRsq(r);if(zero)d[0]=1;d=d.map(a=>a*dr);len=(len*.5)**2;let stretch=(d[0]*d[0]+d[1]*d[1])*loRcp(Math.max(Math.abs(d[0]),Math.abs(d[1]))),lx=1+(stretch-1)*len,ly=1-.5*len,lob=.5+(.25-.04-.5)*len,clip=loRcp(lob),sum=[0,0,0],weight=0;
for(let i=0;i<12;i++){let ox=coords[i][0]-fx,oy=coords[i][1]-fy,a=(ox*d[0]+oy*d[1])*lx,b=(ox*(-d[1])+oy*d[0])*ly,dd=Math.min(a*a+b*b,clip),wb=.4*dd-1,wa=lob*dd-1;wb=25/16*wb*wb-(25/16-1);wa*=wa;let w=wb*wa;for(let k=0;k<3;k++)sum[k]+=c[i][k]*w;weight+=w}
return sum.map((n,k)=>Math.min(Math.max(c[3][k],c[4][k],c[7][k],c[8][k]),Math.max(Math.min(c[3][k],c[4][k],c[7][k],c[8][k]),n/weight)))}
function rcasAt(x,y){let b=pixel(easu,RW,RH,x,y-1),d=pixel(easu,RW,RH,x-1,y),e=pixel(easu,RW,RH,x,y),f=pixel(easu,RW,RH,x+1,y),h=pixel(easu,RW,RH,x,y+1),lob=[];for(let k=0;k<3;k++){let lo=Math.min(b[k],d[k],f[k],h[k]),hi=Math.max(b[k],d[k],f[k],h[k]),hitMin=Math.min(lo,e[k])/(4*hi),hitMax=(1-Math.max(hi,e[k]))/(4*lo-4);lob[k]=Math.max(-hitMin,hitMax)}let weight=Math.max(-.1875,Math.min(Math.max(...lob),0))*Math.pow(2,-1),rcp=medRcp(4*weight+1);return e.map((v,k)=>(weight*b[k]+weight*d[k]+weight*h[k]+weight*f[k]+v)*rcp)}
const points=[[0,0],[11,9],[400,500],[960,540],[1919,1079],[700,400],[1100,500],[800,300],[1000,600],[1350,700],[520,700],[1250,850],[1719,378],[303,913],[16,16],[1918,1078]];for(let y=0;y<8;y++)for(let x=0;x<8;x++)points.push([700+x,400+y]);
if(small){points.length=0;for(let y=0;y<OH;y++)for(let x=0;x<OW;x++)points.push([x,y])}let rows=points.map(([x,y])=>{let e=easuAt(x,y),i=(y*OW+x)*4,ea=e.map((z,k)=>easuOutput[i+k]);let hasRcas=x<RW&&y<RH,r=hasRcas?rcasAt(x,y):[],j=(y*RW+x)*4,ra=r.map((z,k)=>final[j+k]);return{x,y,easuExpected:e,easuActual:ea,rcasExpected:r,rcasActual:ra,maxEasuError:Math.max(...e.map((z,k)=>Math.abs(z-ea[k]))),maxRcasError:hasRcas?Math.max(...r.map((z,k)=>Math.abs(z-ra[k]))):0}});let maxEasuError=Math.max(...rows.map(r=>r.maxEasuError)),maxRcasError=Math.max(...rows.map(r=>r.maxRcasError)),passed=maxEasuError<.0003&&maxRcasError<.0003;fs.writeFileSync(path.join(dir,small?'fsr1-tiny-cpu-oracle.json':'fsr1-cpu-oracle.json'),JSON.stringify({source:'AMD FSR v1.0.2 CPU equation; EASU, RCAS 1 stop',maxEasuError,maxRcasError,tolerance:.0003,passed,rows},null,2));console.log(JSON.stringify({maxEasuError,maxRcasError,passed}));if(!passed)process.exitCode=1;
