const fs=require('node:fs'),path=require('node:path'),assert=require('node:assert/strict');
const root=process.argv[2],output=process.argv[3],oracle=JSON.parse(fs.readFileSync(path.join(root,'oracle.json'))),modes={};
for(const mode of ['reference','candidate','overlap']){
 const b=fs.readFileSync(path.join(root,mode+'.f32')),a=new Float32Array(b.buffer,b.byteOffset,b.length/4);let sum=0,mse=0,maxGreenError=0;
 for(let i=0;i<a.length;i+=4){assert(Number.isFinite(a[i])&&a[i]>=0);sum+=a[i];mse+=(a[i]-oracle.expectedRed)**2;maxGreenError=Math.max(maxGreenError,Math.abs(a[i+1]-a[i]/8));}
 modes[mode]={mean:sum/(a.length/4),mse:mse/(a.length/4),pixels:a.length/4,maxGreenError};
}
assert(modes.candidate.mse<modes.reference.mse*.1);assert(Math.abs(modes.candidate.mean/oracle.expectedRed-1)<.05);assert(Math.abs(modes.overlap.mean/oracle.expectedRed-1)<.05);assert(modes.overlap.maxGreenError<.00001);
const resources=JSON.parse(fs.readFileSync(path.join(root,'native.json')));assert(resources.status==='passed'&&['reference','candidate','overlap'].every(m=>resources[m+'Resources']===0));
const result={status:'passed',oracle,modes,ratio:modes.candidate.mse/modes.reference.mse,resources,scope:'Eight rays, 64x64 fixed receiver samples, independent visible emitter area quadrature. Coincident emitter has ten times red and eighty times green energy but first nearest triangle owns the surface.'};fs.writeFileSync(output,JSON.stringify(result,null,2));console.log(JSON.stringify({status:result.status,ratio:result.ratio,overlapMean:modes.overlap.mean}));
