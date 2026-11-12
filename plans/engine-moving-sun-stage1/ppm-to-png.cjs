'use strict';
// Lossless RGB conversion for inspecting the exact P6 evidence; never changes the source.
const fs=require('fs'),zlib=require('zlib'),path=require('path');
const table=Array.from({length:256},(_,i)=>{let c=i;for(let n=0;n<8;n++)c=(c&1)?0xedb88320^(c>>>1):c>>>1;return c>>>0;});
function chunk(type,data){const name=Buffer.from(type),length=Buffer.alloc(4),crc=Buffer.alloc(4);length.writeUInt32BE(data.length);let c=0xffffffff;for(const b of Buffer.concat([name,data]))c=table[(c^b)&255]^(c>>>8);crc.writeUInt32BE((c^0xffffffff)>>>0);return Buffer.concat([length,name,data,crc]);}
for(const file of process.argv.slice(2)){
  const source=fs.readFileSync(file),head=source.subarray(0,128).toString('latin1'),m=/^P6\n(\d+) (\d+)\n255\n/.exec(head);
  if(!m)throw Error('Unexpected P6 header: '+file);const w=+m[1],h=+m[2],rgb=source.subarray(m[0].length);
  if(rgb.length!==w*h*3)throw Error('Unexpected image byte count: '+file);const scan=Buffer.alloc(h*(1+3*w));
  for(let y=0;y<h;y++)rgb.copy(scan,y*(1+3*w)+1,y*3*w,(y+1)*3*w);
  const ihdr=Buffer.alloc(13);ihdr.writeUInt32BE(w,0);ihdr.writeUInt32BE(h,4);ihdr[8]=8;ihdr[9]=2;
  const png=Buffer.concat([Buffer.from([137,80,78,71,13,10,26,10]),chunk('IHDR',ihdr),chunk('IDAT',zlib.deflateSync(scan)),chunk('IEND',Buffer.alloc(0))]);
  const target=path.join(path.dirname(file),path.basename(file,'.ppm')+'.png');fs.writeFileSync(target,png,{flag:'wx'});console.log(target);
}
